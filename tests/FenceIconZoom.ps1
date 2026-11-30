# Run in Windows PowerShell to send native wheel messages to a preview fence.
param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\Ordo.exe' } else { 'build\Ordo.exe' }
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $project $binary))
$settingsType = $assembly.GetType('GlassDesk.Settings')
$load = $settingsType.GetMethod('Load', 'Static,Public,NonPublic', $null, [type[]]@([string]), $null)
$send = $assembly.GetType('GlassDesk.Native').GetMethod('SendMessage')

function Assert($condition, $message) { if (!$condition) { throw $message } }
function Send-Wheel([int]$delta, [int]$modifiers = 0) {
    $wheel = [IntPtr]::new($delta * 65536 + $modifiers)
    $null = $send.Invoke($null, [object[]]@($fence.Handle, 0x020A, $wheel, [IntPtr]::Zero))
}
function Wait-ForSettingsSave {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.ElapsedMilliseconds -lt 350) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 15
    }
}
function Near([double]$a, [double]$b) { [Math]::Abs($a - $b) -lt 0.0005 }

$dir = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('GlassDesk-zoom-' + [guid]::NewGuid().ToString('N'))))
$path = [IO.Path]::Combine($dir.FullName, 'settings.ini')
$app = [Activator]::CreateInstance($assembly.GetType('GlassDesk.App'), [object[]]@($true))
try {
    $app.StartPreview($true)
    [IO.File]::WriteAllLines($path, @('ficon.cat.folders=large','ficon.cat.docs=small','ficon.cat.images=medium',
        'ftrans.cat.docs=36','ftrans.cat.images=47'))
    $cfg = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert ((Near $cfg.FenceIconZoom['cat.folders'] 1.3) -and (Near $cfg.FenceIconZoom['cat.docs'] 0.8) -and
        (Near $cfg.FenceIconZoom['cat.images'] 1)) 'Icon sizes saved with the previous presets were not preserved.'
    Assert ($cfg.FenceTransparency -eq 36) 'The previous background setting was not migrated to the shared value.'
    $cfg.ShowFences = $true
    $cfg.KeepBehindWindows = $false
    $app.Settings = $cfg
    $app.Rebuild()
    $fence = $app.DesktopFences() | Where-Object Id -eq 'cat.apps' | Select-Object -First 1
    $fence.SetPanelBounds([Drawing.Rectangle]::new(120, 120, 280, 120))
    $compactBounds = $fence.PanelBounds
    $id = $fence.Id
    $members = [Reflection.BindingFlags]'Instance,NonPublic'
    $scroll = $fence.GetType().GetField('scroll', $members)
    $tileWidth = $fence.GetType().GetProperty('TileW', $members)
    $tileHeight = $fence.GetType().GetProperty('TileH', $members)
    $imageSize = $fence.GetType().GetProperty('ImageSize', $members)
    $displayedZoom = $fence.GetType().GetProperty('IconScale', $members)
    $mediumImage = $imageSize.GetValue($fence, $null)
    $mediumGap = $tileWidth.GetValue($fence, $null) - $mediumImage
    $rowPadding = $tileHeight.GetValue($fence, $null) - $mediumImage
    $mkShift = 0x0004
    $mkControl = 0x0008

    Send-Wheel -120
    Assert ($scroll.GetValue($fence) -gt 0 -and !$cfg.FenceIconZoom.ContainsKey($id)) 'Plain wheel should scroll without resizing icons.'
    Send-Wheel 120 $mkShift
    Assert ($scroll.GetValue($fence) -eq 0 -and !$cfg.FenceIconZoom.ContainsKey($id)) 'Shift wheel should scroll without resizing icons.'
    $fence.RedrawBeforeShow()
    $fence.Show()
    Send-Wheel 30 $mkControl
    Assert (Near $cfg.FenceIconZoom[$id] 1.02) 'A partial wheel delta should change the zoom proportionally.'
    $firstFrame = $displayedZoom.GetValue($fence, $null)
    Assert ($firstFrame -gt 1 -and $firstFrame -lt 1.02) 'The first wheel event did not draw an intermediate scale immediately.'
    Send-Wheel 90 $mkControl
    Assert (Near $cfg.FenceIconZoom[$id] 1.08) 'A full wheel step did not add up linearly.'
    $started = $fence.GetType().GetField('zoomStarted', $members)
    $draw = $fence.GetType().GetMethod('DrawZoomFrame', $members)
    $started.SetValue($fence, [int]([Environment]::TickCount - 36))
    $draw.Invoke($fence, [object[]]@($null,[EventArgs]::Empty))
    $intermediate = $displayedZoom.GetValue($fence, $null)
    Assert ($intermediate -gt 1 -and $intermediate -lt 1.08) 'The animation did not render an intermediate icon size.'
    Wait-ForSettingsSave
    Assert ($imageSize.GetValue($fence, $null) -gt $mediumImage) 'The rendered icons did not reach the new size.'
    $fence.SetPanelBounds([Drawing.Rectangle]::new(120, 120, 320, 230))
    $bounds = $fence.PanelBounds
    Send-Wheel 4200 $mkControl
    $largeScroll = $scroll.GetValue($fence)
    Send-Wheel 120 $mkControl
    Assert ((Near $cfg.FenceIconZoom[$id] 3.6) -and $scroll.GetValue($fence) -eq $largeScroll) 'Zoom should stay at the upper limit without scrolling.'
    Wait-ForSettingsSave
    $largeImage = $imageSize.GetValue($fence, $null)
    Assert ($largeImage -eq [Math]::Round($mediumImage * 3.6)) 'A large fence did not display the new maximum icon size.'
    Assert (($tileWidth.GetValue($fence, $null) - $largeImage) -le $mediumGap -and
        ($tileHeight.GetValue($fence, $null) - $largeImage) -eq $rowPadding) 'Icon zoom expanded the spacing between files.'
    $loaded = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert (Near $loaded.FenceIconZoom[$id] 3.6) 'The enlarged scale was lost when reloading settings.'
    $fence.SetPanelBounds($compactBounds)
    $content = $fence.GetType().GetProperty('Content', $members).GetValue($fence, $null)
    $topInset = $fence.GetType().GetProperty('ImageTopInset', $members).GetValue($fence, $null)
    Assert (($imageSize.GetValue($fence, $null) + $topInset) -le $content.Height) 'A compact fence cuts off the enlarged icon.'
    $fence.SetPanelBounds($bounds)
    Assert ($imageSize.GetValue($fence, $null) -eq $largeImage) 'Resizing the fence did not restore the saved scale.'
    $null = $cfg.LockedPanels.Add($id)
    Send-Wheel -6000 $mkControl
    Assert (Near $cfg.FenceIconZoom[$id] 0.65) 'Zoom should stay within the lower limit.'
    Send-Wheel 150 $mkControl
    Wait-ForSettingsSave
    Assert ((Near $cfg.FenceIconZoom[$id] 0.75) -and $imageSize.GetValue($fence, $null) -lt $mediumImage) 'An icon can shrink inside a fence with locked bounds.'
    Assert ($fence.PanelBounds -eq $bounds -and (Near $cfg.FenceIconZoom['cat.folders'] 1.3)) 'Zoom affected the fence bounds or other fences.'

    $loaded = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert (Near $loaded.FenceIconZoom[$id] 0.75) 'The icon scale did not persist.'

    $null = $cfg.Collapsed.Add($id)
    Send-Wheel 120 $mkControl
    Assert (Near $cfg.FenceIconZoom[$id] 0.75) 'A collapsed fence should ignore icon zoom.'
    'PASS: linear Ctrl-wheel zoom, Shift and plain scrolling, legacy sizes, bounds and settings persistence.'
} finally {
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
    [IO.File]::Delete($path)
    [IO.File]::Delete($path + '.tmp')
    $dir.Delete()
}
