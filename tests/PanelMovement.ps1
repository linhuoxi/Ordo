param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\GlassDesk.exe' } else { 'build\GlassDesk.exe' }
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $project $binary))

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class GlassDeskPanelOrder {
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    public static bool IsAbove(IntPtr candidate, IntPtr other) {
        for (int i = 0; other != IntPtr.Zero && i < 4096; i++) {
            other = GetWindow(other, 3); // GW_HWNDPREV
            if (other == candidate) return true;
        }
        return false;
    }
}
'@

$app = [Activator]::CreateInstance($assembly.GetType('GlassDesk.App'), [object[]]@($true))
$app.StartPreview($true)
$app.Settings.KeepBehindWindows = $true
$bounds = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$panels = @($app.DesktopFences() | Select-Object -First 2)
try {
    $x = $bounds.Left + 64
    foreach ($panel in $panels) {
        $panel.SetPanelBounds([Drawing.Rectangle]::new($x, ($bounds.Top + 64), 320, 160))
        $panel.RedrawBeforeShow()
        $panel.Show()
        $panel.Redraw()
        $x += 36
    }
    [Windows.Forms.Application]::DoEvents()
    $front, $back = $panels
    if (![GlassDeskPanelOrder]::IsAbove($front.Handle,$back.Handle)) { $front, $back = $back, $front }
    if (![GlassDeskPanelOrder]::IsAbove($front.Handle,$back.Handle)) { throw 'The windows have no comparable z-order.' }

    $initial = $front.Location
    $front.Location = [Drawing.Point]::new(($initial.X + 54),($initial.Y + 32))
    [Windows.Forms.Application]::DoEvents()
    if (!$front.Visible -or $front.Location -eq $initial) { throw 'The test window did not move.' }
    if (![GlassDeskPanelOrder]::IsAbove($front.Handle,$back.Handle)) {
        throw 'Moving an existing fence lowered it behind the other fence.'
    }
    $front.Redraw()
    [Windows.Forms.Application]::DoEvents()
    if (![GlassDeskPanelOrder]::IsAbove($front.Handle,$back.Handle)) {
        throw 'Repainting the moved fence changed its stacking order.'
    }
    'PASS: moving and repainting a visible layered fence keeps its stacking order.'
} finally {
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
}
