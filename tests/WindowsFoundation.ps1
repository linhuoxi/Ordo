# Run using Windows PowerShell (the same .NET Framework runtime as GlassDesk).
param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\Ordo.exe' } else { 'build\Ordo.exe' }
$exe = Join-Path $repo $binary
$assembly = [Reflection.Assembly]::LoadFrom($exe)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
function Assert($condition, $message) { if (!$condition) { throw $message } }
$settings = $assembly.GetType('GlassDesk.Settings')
$load = $settings.GetMethod('Load', $flags, $null, [type[]]@([string]), $null)
$reader = $assembly.GetType('GlassDesk.FenceTemplate').GetMethod('Read', $flags)
Assert ((Get-Item -LiteralPath $exe).VersionInfo.ProductName -eq 'Ordo') 'Windows product name was not updated'
$menuMatch = $assembly.GetType('GlassDesk.DesktopMenu').GetMethod('MatchesRegistration', $flags)
$legacyExe = Join-Path (Split-Path $exe) 'GlassDesk.exe'
$legacyCommand = '"' + $legacyExe + '" --settings'
Assert ($menuMatch.Invoke($null, [object[]]@($legacyCommand, $exe.PSObject.BaseObject))) 'Existing desktop menu command did not match'
$otherCommand = '"C:\Other\GlassDesk.exe" --settings'
Assert (!$menuMatch.Invoke($null, [object[]]@($otherCommand, $exe.PSObject.BaseObject))) 'Desktop menu migration matched an unrelated installation'
$sample = Get-ChildItem -LiteralPath (Join-Path $repo 'examples') -Filter '*.json' | Select-Object -First 1
$stream = $sample.OpenRead()
try { $template = $reader.Invoke($null, @($stream)) } finally { $stream.Dispose() }
Assert ($template.Masks.Count -eq 3) 'Expected three rules'
foreach ($invalid in @('{}','{"version":2,"kind":"fence","title":"test","masks":[]}',
                        '{"version":1,"kind":"fence","title":"test","masks":["a/b"]}')) {
    $stream = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($invalid))
    $rejected = $false
    try { $null = $reader.Invoke($null, @($stream)) } catch { $rejected = $true } finally { $stream.Dispose() }
    Assert $rejected 'Invalid template was accepted'
}
foreach ($name in 'zh.txt','ru.txt','es.txt') {
    Assert ($assembly.GetManifestResourceNames() -contains "GlassDesk.lang.$name") "Missing language $name"
}
$folder = Join-Path ([IO.Path]::GetTempPath()) ('GlassDesk-check-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($folder)
$path = Join-Path $folder 'settings.ini'
$oldLang = $env:GLASSDESK_PREVIEW_LANG
try {
    $env:GLASSDESK_PREVIEW_LANG = 'zh'
    $cfg = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert (!$cfg.ShowFences -and !$cfg.ShowClock -and !$cfg.ShowNotes -and !$cfg.ShowWeather -and !$cfg.HideDesktopIcons) 'Unexpected first-run settings'
    $appType = $assembly.GetType('GlassDesk.App')
    $app = [Activator]::CreateInstance($appType, [object[]]@($true))
    $app.StartPreview($true)
    $app.Settings = $cfg
    $create = $appType.GetMethod('CreateCustomFence', [Reflection.BindingFlags]'Instance,NonPublic')
    $null = $create.Invoke($app, [object[]]@($template.Title,$template.Masks))
    Assert (!$cfg.ShowFences) 'Import changed the desktop view before confirmation'
    $form = $app.MakeOrganize()
    $groups = $form.GetType().GetField('groups','Instance,NonPublic').GetValue($form)
    $group = @($groups | Where-Object Title -eq $template.Title)[0]
    Assert ($group.Items.Count -eq 1) 'Preview missed a template while native view was active'
    $on = $form.GetType().GetField('on','Instance,NonPublic').GetValue($form)
    $off = [Activator]::CreateInstance($group.Items.GetType())
    $skipped = $on | Where-Object { !$_.Path.EndsWith('screenshot-1.png') } | Select-Object -First 1
    $null = $on.Remove($skipped)
    $off.Add($skipped)
    $apply = $appType.GetMethod('ApplyOrganize',[Reflection.BindingFlags]'Instance,NonPublic')
    $apply.Invoke($app, [object[]]@($on.PSObject.BaseObject,$off.PSObject.BaseObject))
    $form.Dispose()
    Assert ($cfg.HideDesktopIcons -and $cfg.ShowFences -and $cfg.Groups.Count -eq 1) 'Grouped desktop and compact layout failed'
    Assert ($cfg.Pins[$skipped.Path] -eq 'cust.unsorted') 'Unchecked item was lost'
    $fence = $app.Windows | Where-Object { $_.Id -eq $group.Id } | Select-Object -First 1
    Assert ($fence.Items.Count -eq 1 -and $fence.Items[0].Path.EndsWith('screenshot-1.png')) 'Import did not classify the preview desktop'
    $screenshotPath = $fence.Items[0].Path
    $app.Pin($screenshotPath, 'cat.images')
    $app.Rebuild()
    Assert ($cfg.Pins[$screenshotPath] -eq 'cat.images' -and $fence.Items.Count -eq 0) 'Explicit drop to a category did not override the rule'
    $app.Unpin($screenshotPath)
    $app.Rebuild()
    Assert ($fence.Items.Count -eq 1) 'Removing the manual assignment did not restore rule-based grouping'
    $null = $cfg.LockedPanels.Add($fence.Id)
    Assert $fence.LayoutLocked 'Individual fence lock was ignored'
    $theme = $app.Theme
    foreach ($color in @($theme.Accent,$theme.Text,$theme.SubText,$theme.Tint,$theme.Border,$theme.Hover)) {
        Assert ($color.R -eq $color.G -and $color.G -eq $color.B) 'Colored chrome in the monochrome theme'
    }
    $cfg.ShowWeather = $true
    $cfg.Save($true)
    $loaded = $load.Invoke($null,[object[]]@($path.PSObject.BaseObject))
    Assert ($loaded.ShowWeather -and $loaded.Titles[$fence.Id] -ceq $template.Title -and $loaded.Rules.Count -eq 3) 'Settings round trip failed'
    Assert ($loaded.LockedPanels.Contains($fence.Id)) 'Individual fence lock was not saved'
    $restore = $appType.GetMethod('SetDesktopView', [Reflection.BindingFlags]'Instance,NonPublic', $null,
        [type[]]@([bool], [Func[bool]]), $null)
    $script:restoreCalls = 0
    $denied = [Func[bool]] { $script:restoreCalls++; return $false }
    $failed = $false
    try { $restore.Invoke($app, [object[]]@($false, $denied)) }
    catch {
        $cause = $_.Exception
        while ($cause.InnerException) { $cause = $cause.InnerException }
        if ($cause -isnot [InvalidOperationException]) { throw }
        $failed = $true
    }
    Assert ($failed -and $script:restoreCalls -eq 1 -and $cfg.ShowFences -and $cfg.HideDesktopIcons) 'A failed recovery hid the groups'
    Assert ($load.Invoke($null, [object[]]@($path.PSObject.BaseObject)).ShowFences) 'A failed recovery changed saved configuration'
    $confirmed = [Func[bool]] { $script:restoreCalls++; return $cfg.ShowFences }
    $restore.Invoke($app, [object[]]@($false, $confirmed))
    Assert ($script:restoreCalls -eq 2 -and !$cfg.HideDesktopIcons -and !$cfg.ShowFences -and $cfg.Rules.Count -eq 3) 'Restore did not confirm icon visibility before changing the desktop view'
    $app.ShowSettings(3)
    $form = [Windows.Forms.Application]::OpenForms | Where-Object { $_.GetType().Name -eq 'SettingsForm' } | Select-Object -First 1
    Assert ($null -ne $form) 'Organizer settings failed to open'
    Assert ($form.Text.StartsWith('Ordo ')) 'Settings title does not contain the new product name'
    $send = $assembly.GetType('GlassDesk.Native').GetMethod('SendMessage')
    $null = $send.Invoke($null, [object[]]@($form.Handle, 0x0112, [IntPtr]0xf020, [IntPtr]::Zero))
    $app.Rebuild()
    Assert ($form.WindowState -eq [Windows.Forms.FormWindowState]::Minimized) 'Settings repaints or rebuilds overrode Windows minimization.'
    $app.ShowSettings(0)
    Assert ($form.WindowState -eq [Windows.Forms.FormWindowState]::Normal) 'Opening Settings explicitly did not restore it.'
    $form.ShowPage(0)
    $form.Close()

    $app.SetRecentFence($true)
    $recent = $app.AllFences() | Where-Object { $_.Kind.ToString() -eq 'Recent' } | Select-Object -First 1
    Assert ($recent.Items.Count -gt 0 -and !$recent.AllowDrop -and !$recent.HoldsDesktopItems) 'Recent fence is missing or exposes files for moving.'
    $app.SetRecentFence($false)
    Assert ($recent.IsDisposed) 'Disabling the recent fence did not close it.'

    $text = $app.CreateTextFence()
    Assert ($text.Kind.ToString() -eq 'Text' -and !$text.AllowDrop) 'Text fence was not created.'
    $fenceMembers = [Reflection.BindingFlags]'Instance,NonPublic'
    $text.GetType().GetMethod('EditText', $fenceMembers).Invoke($text, @())
    $editor = $text.GetType().GetField('editor', $fenceMembers).GetValue($text)
    $editor.GetType().GetField('box', $fenceMembers).GetValue($editor).Text = "First line`r`nSecond line = saved"
    $editor.Close()
    $renameTimer = [Windows.Forms.Timer]::new()
    $renameTimer.Interval = 20
    $renameTimer.Add_Tick({
        $dialog = [Windows.Forms.Application]::OpenForms | Where-Object {
            $_.Modal -and @($_.Controls | Where-Object { $_ -is [Windows.Forms.TextBox] }).Count -eq 1
        } | Select-Object -First 1
        if ($dialog) {
            $input = $dialog.Controls | Where-Object { $_ -is [Windows.Forms.TextBox] } | Select-Object -First 1
            $input.Text = 'My text fence'
            $dialog.DialogResult = [Windows.Forms.DialogResult]::OK
        }
    })
    $renameTimer.Start()
    try {
        $text.GetType().GetMethod('OnDoubleClickAt',$fenceMembers).Invoke($text,[object[]]@([Drawing.Point]::new(35,30)))
    } finally { $renameTimer.Dispose() }
    Assert ($text.Caption -eq 'My text fence') 'Double-clicking the fence title did not open rename.'
    $cfg.FenceTransparency = 40
    $radiusOption = [Enum]::Parse($assembly.GetType('GlassDesk.FenceOption'), 'CornerRadius')
    $cfg.FenceStyle.Set($radiusOption, '32')
    $bitmap = $text.RenderBitmap()
    try {
        $sample = $bitmap.GetPixel(28, $bitmap.Height - 28)
        Assert ($sample.A -eq 153) 'Background transparency was not rendered in the panel bitmap.'
    } finally { $bitmap.Dispose() }
    $cfg.Save($true)
    $loaded = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert ($loaded.TextFences[$text.Id] -ceq "First line`nSecond line = saved" -and $loaded.Titles[$text.Id] -eq 'My text fence' -and
        $loaded.FenceTransparency -eq 40 -and $loaded.FenceStyle.Read($radiusOption, '') -eq '32') 'Text, title or appearance failed to persist.'

    $menu = $text.GetType().GetMethod('MakeFenceMenu', $fenceMembers).Invoke($text, @())
    try {
        $menuItems = @($menu.Items | Where-Object { $_ -is [Windows.Forms.ToolStripMenuItem] })
        $lang = $assembly.GetType('GlassDesk.Lang').GetMethod('L', $flags)
        $expected = @('Create fence','Create mapped fence','Show recent fence','Create text fence','Dissolve fence','Organize fence',
            'Rename fence','Roll up','Lock fence','Settings center') | ForEach-Object { $lang.Invoke($null, [object[]]@($_.PSObject.BaseObject)) }
        Assert (($menuItems.Text -join '|') -ceq ($expected -join '|')) 'Fence menu items or order changed.'
        $menuItems[7].PerformClick()
        Assert ($cfg.Collapsed.Contains($text.Id)) 'The menu did not roll up the text fence.'
        $menuItems[8].PerformClick()
        Assert ($text.LayoutLocked) 'The menu did not lock the fence.'
        $menuItems[9].PerformClick()
        $form = [Windows.Forms.Application]::OpenForms | Where-Object { $_.GetType().Name -eq 'SettingsForm' } | Select-Object -First 1
        Assert ($form.CurrentPage -eq 1) 'Settings Center did not open the shared Appearance page.'
        $slider = $form.Controls.Find('FenceTransparency',$true)[0]
        $slider.Value = 56
        Assert ($cfg.FenceTransparency -eq 56) 'Moving the slider did not update the shared transparency.'
        $form.Controls.Find('FenceShadow',$true)[0].SelectedIndex = 0
        Assert (!$cfg.ShowFenceShadow) 'The shadow setting did not take effect.'
        $form.Controls.Find('FenceRadius',$true)[0].Value = 16
        $app.SetRecentFence($true)
        $newRecent = $app.AllFences() | Where-Object { $_.Kind.ToString() -eq 'Recent' } | Select-Object -First 1
        Assert ($text.CornerRadius -eq 16 -and $newRecent.CornerRadius -eq 16) 'The radius setting was not shared by all boxes.'
        $form.Controls.Find('FenceAppearanceTabs',$true)[0].SelectedIndex = 1
        [Windows.Forms.Application]::DoEvents()
        $gap = $form.Controls.Find('HorizontalGap',$true)[0]
        $iconOnlyCount = $form.Controls.Find('IconsOnly',$true).Length
        $shieldCount = $form.Controls.Find('Shield',$true).Length
        Assert ($null -ne $gap -and $iconOnlyCount -eq 1 -and $shieldCount -eq 1) "The Icon theme page is missing layout options (icons only: $iconOnlyCount, shield: $shieldCount)."
        $gap.Value = 23
        $gapOption = [Enum]::Parse($assembly.GetType('GlassDesk.FenceOption'), 'HorizontalGap')
        Assert ($cfg.FenceStyle.Read($gapOption, '') -eq '23') 'Changing icon spacing did not affect the shared style.'
        $form.Controls.Find('RestoreFenceDefaults',$true)[0].PerformClick()
        [Windows.Forms.Application]::DoEvents()
        Assert ($cfg.FenceStyle.Read($gapOption, '') -eq '' -and $newRecent.CornerRadius -eq 16) 'Restoring Icon theme defaults reset another tab.'
        $app.SetRecentFence($false)
        $form.Close()

        $menu.Show([Drawing.Point]::new(80, 80))
        Assert ($menu.Visible) 'The fence menu did not open.'
        $check = $menu.GetType().GetMethod('CheckFocus', $fenceMembers)
        $check.Invoke($menu, [object[]]@($menu.Handle,0,[Drawing.Point]::new(90,90)))
        Assert ($menu.Visible) 'The menu closed while its own window had focus.'
        $check.Invoke($menu, [object[]]@([IntPtr](-2000),0,[Drawing.Point]::new(90,90)))
        Assert (!$menu.Visible) 'The menu remained open after focus moved away.'
        $menu.Show([Drawing.Point]::new(80, 80))
        $null = $send.Invoke($null, [object[]]@($menu.Handle, 0x001f, [IntPtr]::Zero, [IntPtr]::Zero))
        Assert (!$menu.Visible) 'The menu ignored the system cancellation message.'
    } finally { $menu.Dispose() }

    $mapped = [IO.Directory]::CreateDirectory((Join-Path $folder 'mapped'))
    $testFile = Join-Path $mapped.FullName 'keep.txt'
    try {
        [IO.File]::WriteAllText($testFile, 'kept')
        $appType.GetMethod('AddMappedFence', $fenceMembers).Invoke($app, [object[]]@($mapped.FullName))
        $mapping = $app.AllFences() | Where-Object { $_.IsFolder } | Select-Object -First 1
        Assert ($mapping.Key -eq $mapped.FullName) 'Mapped fence did not use the chosen path.'
        $appType.GetMethod('RemoveFence', $fenceMembers).Invoke($app, [object[]]@($mapping.Id, $mapping.Key, $mapping.Kind))
        Assert ($mapping.IsDisposed -and [IO.File]::ReadAllText($testFile) -eq 'kept') 'Dissolving a mapped fence affected its files.'
    } finally {
        [IO.File]::Delete($testFile)
        $mapped.Delete()
    }
    $app.SetDesktopView($true)
    $images = $app.DesktopFences() | Where-Object Id -eq 'cat.images' | Select-Object -First 1
    $docs = $app.DesktopFences() | Where-Object Id -eq 'cat.docs' | Select-Object -First 1
    $tabs = @($app.GroupMembers($docs.Id) | ForEach-Object Key)
    Assert ($tabs -contains $images.Id) 'The preview is missing its grouped file tabs.'
    $docs.RedrawBeforeShow()
    $docs.Show()
    $boxBounds = $docs.PanelBounds
    $app.SwitchTo($docs,$images.Id)
    Assert (!$docs.Visible -and $images.Visible -and $images.PanelBounds -eq $boxBounds) 'Switching tabs did not reuse the box position and size.'
    Assert ((($app.GroupMembers($images.Id) | ForEach-Object Key) -join '|') -eq ($tabs -join '|')) 'Switching tabs reordered them.'
    $baseMembers = [Reflection.BindingFlags]'Instance,NonPublic'
    $frame = $images.GetType().BaseType.GetField('frameReady', $baseMembers).GetValue($images)
    $opacity = $images.GetType().BaseType.GetField('presentedOpacity', $baseMembers).GetValue($images)
    $expectedOpacity = $images.GetType().GetProperty('PanelOpacity', $baseMembers).GetValue($images, $null)
    Assert ($frame -and $opacity -eq $expectedOpacity) 'The incoming tab did not present at its configured opacity.'
    $cfg.Save($true)
    $loaded = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert ($loaded.GroupSelections[$tabs[0]] -eq $images.Id) 'The active tab was not persisted independently.'
    $originalFiles = @($images.Items | ForEach-Object Path)
    Assert ($originalFiles.Count -gt 0) 'Expected image files in the preview fence.'
    $appType.GetMethod('RemoveFence', $fenceMembers).Invoke($app, [object[]]@($images.Id, $images.Key, $images.Kind))
    $unassigned = $app.DesktopFences() | Where-Object Id -eq 'cust.unsorted' | Select-Object -First 1
    $unassignedFiles = @($unassigned.Items | ForEach-Object Path)
    foreach ($itemPath in $originalFiles) {
        Assert ($unassignedFiles -contains $itemPath) 'A desktop icon disappeared when its category fence was dissolved.'
    }
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
    'PASS: rules, desktop restore, recent and text fences, menu order, transparency, mapping and persistence.'
} finally {
    $env:GLASSDESK_PREVIEW_LANG = $oldLang
    [IO.File]::Delete($path)
    [IO.File]::Delete($path + '.tmp')
    [IO.Directory]::Delete($folder)
}
