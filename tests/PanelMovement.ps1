param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\Ordo.exe' } else { 'build\Ordo.exe' }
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

function Assert($condition, $message) { if (!$condition) { throw $message } }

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

    $members = [Reflection.BindingFlags]'Instance,NonPublic'
    $base = $front.GetType().BaseType
    $panel = $base.GetField('Panel', $members).GetValue($front)
    $hit = $base.GetMethod('ResizeZone', $members)
    $middleX = [int]($panel.X + $panel.Width / 2)
    $middleY = [int]($panel.Y + $panel.Height / 2)
    $points = @(
        @{ X = $panel.Left + 10; Y = $middleY; Edge = 'Left' },
        @{ X = $panel.Right - 10; Y = $middleY; Edge = 'Right' },
        @{ X = $middleX; Y = $panel.Top + 10; Edge = 'Top' },
        @{ X = $middleX; Y = $panel.Bottom - 10; Edge = 'Bottom' },
        @{ X = $panel.Left + 18; Y = $panel.Top + 18; Edge = 'Left, Top' },
        @{ X = $panel.Right - 18; Y = $panel.Bottom - 18; Edge = 'Right, Bottom' },
        @{ X = $panel.Right - 18; Y = $panel.Top + 18; Edge = 'Right, Top' },
        @{ X = $panel.Left + 18; Y = $panel.Bottom - 18; Edge = 'Bottom, Left' },
        @{ X = $middleX; Y = $middleY; Edge = 'None' }
    )
    foreach ($sample in $points) {
        $point = [Drawing.Point]::new($sample.X, $sample.Y)
        Assert ($hit.Invoke($front, @($point)).ToString() -eq $sample.Edge) "Resize missed $($sample.Edge)."
    }
    $point = [Drawing.Point]::new($panel.Left + 4, $middleY)
    $app.Settings.LockPositions = $true
    Assert ($hit.Invoke($front, @($point)).ToString() -eq 'None') 'A locked fence could still be resized.'
    $app.Settings.LockPositions = $false
    $from = $front.PanelBounds
    $base.GetField('zone', $members).SetValue($front, [Enum]::Parse($hit.ReturnType, 'Left, Top'))
    $base.GetField('resizeWorkArea', $members).SetValue($front, $bounds)
    $base.GetField('downBounds', $members).SetValue($front, $from)
    $base.GetField('downScreen', $members).SetValue($front, [Drawing.Point]::new(300,300))
    $resized = $base.GetMethod('ResizeBounds', $members).Invoke($front, @([Drawing.Point]::new(280,270)))
    Assert ($resized.Left -eq $from.Left - 20 -and $resized.Top -eq $from.Top - 30 -and
        $resized.Right -eq $from.Right -and $resized.Bottom -eq $from.Bottom) 'Left/top resizing moved the opposite corner.'

    foreach ($window in $app.Windows) { $window.Wanted = $window -in $panels }
    $surface = $app.GetType().GetField('PanelSurface', $members).GetValue($app)
    $surface.Dispose()
    $app.ToggleClean()
    Assert (!$front.Visible -and !$back.Visible) 'Double-click clean mode did not hide the fences.'
    $app.ToggleClean()
    Assert ($front.Visible -and $back.Visible) 'Double-click clean mode did not bring back the fences.'
    Assert ($surface.DeviceContext -eq [IntPtr]::Zero) 'Returning to an unchanged fence forced a complete redraw.'
    $app.ToggleClean()
    $front.SetPanelBounds($resized)
    $app.ToggleClean()
    Assert ($front.Visible -and $front.PanelBounds -eq $resized -and $surface.DeviceContext -ne [IntPtr]::Zero) 'A fence changed while hidden did not refresh when shown.'
    'PASS: stacking order, resize edges and anchors, and repaint-free hide/show for unchanged fences.'
} finally {
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
}
