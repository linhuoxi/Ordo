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
    $form.ShowPage(0)
    $form.Close()
    'PASS: compiled resources, template validation, preview classification, persisted rules and preferences, settings window.'
} finally {
    $env:GLASSDESK_PREVIEW_LANG = $oldLang
    [IO.File]::Delete($path)
    [IO.File]::Delete($path + '.tmp')
    [IO.Directory]::Delete($folder)
}
