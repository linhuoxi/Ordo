# Run in Windows PowerShell, one process per build for a fresh panel icon cache.
param([int]$Count = 600, [switch]$Staged)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\GlassDesk.exe' } else { 'build\GlassDesk.exe' }
$asm = [Reflection.Assembly]::LoadFrom((Join-Path $root $binary))
$dir = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('GlassDesk-perf-' + [guid]::NewGuid())))
$created = @()
try {
    $created = for ($i=0; $i -lt $Count; $i++) {
        $path = [IO.Path]::Combine($dir.FullName, ('item-{0:D4}.txt' -f $i))
        [IO.File]::WriteAllText($path, 'benchmark')
        $path
    }
    $app = [Activator]::CreateInstance($asm.GetType('GlassDesk.App'), [object[]]@($true))
    $app.StartPreview($true)
    $form = $app.MakeOrganize()
    $groups = $form.GetType().GetField('groups','Instance,NonPublic').GetValue($form)
    $one = $groups[0]
    $groups.Clear()
    $groups.Add($one)
    $listMethod = $asm.GetType('GlassDesk.Organizer').GetMethod('List')
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $items = $listMethod.Invoke($null, [object[]]@($dir.FullName))
    $clock.Stop()
    $scan = $clock.Elapsed.TotalMilliseconds
    $one.Items = $items
    $clock.Restart()
    $form.Render().Dispose()
    $clock.Stop()
    $first = $clock.Elapsed.TotalMilliseconds
    $tried = $asm.GetType('GlassDesk.DesktopItem').GetField('iconTried', 'Instance,NonPublic')
    $loaded = @($items | Where-Object { $tried.GetValue($_) }).Count
    $repeat = @(1..7 | ForEach-Object {
        $clock.Restart(); $form.Render().Dispose(); $clock.Stop(); $clock.Elapsed.TotalMilliseconds
    } | Sort-Object)
    'Files={0} scan_ms={1:F1} first_preview_ms={2:F1} subsequent_preview_median_ms={3:F1} icons_requested={4}' -f $items.Count,$scan,$first,$repeat[3],$loaded
    foreach ($item in $items) { $item.Dispose() }
    $form.Dispose()
} finally {
    foreach ($path in $created) { [IO.File]::Delete($path) }
    $dir.Delete()
}
