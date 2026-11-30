# Run in Windows PowerShell to send native wheel messages to a preview fence.
param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\GlassDesk.exe' } else { 'build\GlassDesk.exe' }
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $project $binary))
$settingsType = $assembly.GetType('GlassDesk.Settings')
$load = $settingsType.GetMethod('Load', 'Static,Public,NonPublic', $null, [type[]]@([string]), $null)
$send = $assembly.GetType('GlassDesk.Native').GetMethod('SendMessage')

function Assert($condition, $message) { if (!$condition) { throw $message } }
function Send-Wheel([int]$delta, [int]$modifiers = 0) {
    $wheel = [IntPtr]::new($delta * 65536 + $modifiers)
    $null = $send.Invoke($null, [object[]]@($fence.Handle, 0x020A, $wheel, [IntPtr]::Zero))
}

$dir = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('GlassDesk-zoom-' + [guid]::NewGuid().ToString('N'))))
$path = [IO.Path]::Combine($dir.FullName, 'settings.ini')
$app = [Activator]::CreateInstance($assembly.GetType('GlassDesk.App'), [object[]]@($true))
try {
    $app.StartPreview($true)
    $cfg = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    $cfg.ShowFences = $true
    $cfg.KeepBehindWindows = $false
    $app.Settings = $cfg
    $app.Rebuild()
    $fence = $app.DesktopFences() | Where-Object Id -eq 'cat.apps' | Select-Object -First 1
    $fence.SetPanelBounds([Drawing.Rectangle]::new(120, 120, 280, 120))
    $bounds = $fence.PanelBounds
    $id = $fence.Id
    $members = [Reflection.BindingFlags]'Instance,NonPublic'
    $scroll = $fence.GetType().GetField('scroll', $members)
    $tileWidth = $fence.GetType().GetProperty('TileW', $members)
    $mediumWidth = $tileWidth.GetValue($fence, $null)
    $mkShift = 0x0004
    $mkControl = 0x0008

    Send-Wheel -120
    Assert ($scroll.GetValue($fence) -gt 0 -and !$cfg.FenceIcons.ContainsKey($id)) 'Plain wheel should scroll without resizing icons.'
    Send-Wheel 30 $mkControl
    Assert (!$cfg.FenceIcons.ContainsKey($id)) 'A partial wheel step resized icons.'
    Send-Wheel 90 $mkControl
    Assert ($cfg.FenceIcons[$id] -eq 'large' -and $tileWidth.GetValue($fence, $null) -gt $mediumWidth) 'Ctrl wheel should enlarge icons.'
    $largeScroll = $scroll.GetValue($fence)
    Send-Wheel 120 $mkControl
    Assert ($cfg.FenceIcons[$id] -eq 'large' -and $scroll.GetValue($fence) -eq $largeScroll) 'At the large limit, modified wheel should neither wrap nor scroll.'
    Send-Wheel -120 $mkShift
    Assert (!$cfg.FenceIcons.ContainsKey($id) -and $tileWidth.GetValue($fence, $null) -eq $mediumWidth) 'Shift wheel should restore the medium size.'
    $null = $cfg.LockedPanels.Add($id)
    Send-Wheel -120 $mkShift
    Assert ($cfg.FenceIcons[$id] -eq 'small' -and $tileWidth.GetValue($fence, $null) -lt $mediumWidth) 'An icon can shrink inside a fence with locked bounds.'
    Assert ($fence.PanelBounds -eq $bounds -and $cfg.FenceIcons.Count -eq 1) 'Zoom affected the fence bounds or other fences.'

    $loaded = $load.Invoke($null, [object[]]@($path.PSObject.BaseObject))
    Assert ($loaded.FenceIcons[$id] -eq 'small') 'The icon size did not persist.'

    $null = $cfg.Collapsed.Add($id)
    Send-Wheel 120 $mkControl
    Assert ($cfg.FenceIcons[$id] -eq 'small') 'A collapsed fence should ignore icon zoom.'
    'PASS: Ctrl and Shift wheel zoom, standard scrolling, locked bounds and settings persistence.'
} finally {
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
    [IO.File]::Delete($path)
    [IO.File]::Delete($path + '.tmp')
    $dir.Delete()
}
