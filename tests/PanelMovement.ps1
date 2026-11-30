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
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region, int x, int y);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr region);
    public static bool CanMinimize(IntPtr window) { return (GetWindowLong(window, -16) & 0x00020000) != 0; }
    public static bool IsClickThrough(IntPtr window) { return (GetWindowLong(window, -20) & 0x00000020) != 0; }
    public static bool AcceptsAt(IntPtr window, int x, int y) {
        IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
        try { return GetWindowRgn(window, rgn) > 0 && PtInRegion(rgn, x, y); }
        finally { DeleteObject(rgn); }
    }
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
function Get-PanelFrame($window) {
    $frame = $window.RenderBitmap()
    $stream = [IO.MemoryStream]::new()
    try {
        $frame.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
        [Convert]::ToBase64String($stream.ToArray())
    } finally { $frame.Dispose(); $stream.Dispose() }
}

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

    $beforeMinimize = $front.PanelBounds
    Assert (![GlassDeskPanelOrder]::CanMinimize($front.Handle)) 'The fence has the native minimize-box style used by Show Desktop.'
    $native = $assembly.GetType('GlassDesk.Native')
    $send = $native.GetMethod('SendMessage')
    $null = $send.Invoke($null, [object[]]@($front.Handle, 0x0112, [IntPtr]::new(0xF020), [IntPtr]::Zero))
    [Windows.Forms.Application]::DoEvents()
    Assert ($front.Visible -and $front.WindowState -eq [Windows.Forms.FormWindowState]::Normal -and $front.PanelBounds -eq $beforeMinimize) 'A system minimize command changed the fence window.'
    $null = $native.GetMethod('ShowWindow').Invoke($null, [object[]]@($front.Handle, 7)) # SW_SHOWMINNOACTIVE
    [Windows.Forms.Application]::DoEvents()
    Assert ($front.Visible -and $front.WindowState -eq [Windows.Forms.FormWindowState]::Normal -and $front.PanelBounds -eq $beforeMinimize) 'A direct Win32 minimize did not restore the fence to its original bounds.'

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
    $desktop = $native.GetMethod('DesktopOwner').Invoke($null, $null)
    if ($desktop -ne [IntPtr]::Zero) {
        Assert ($native.GetMethod('GetWindow').Invoke($null, [object[]]@($front.Handle, [uint32]4)) -eq $desktop) 'Showing the fence replaced the Explorer owner with a WinForms hidden window.'
    }
    $displayLayer = $base.GetField('displayLayer', $members).GetValue($front)
    Assert ($displayLayer -and [GlassDeskPanelOrder]::IsClickThrough($displayLayer.Handle)) 'The visual layer accepts mouse input.'
    $content = $front.GetType().GetProperty('Content', $members).GetValue($front, $null)
    Assert ([GlassDeskPanelOrder]::AcceptsAt($front.Handle, ($panel.Left + 20), ($panel.Top + 20))) 'The title bar is not interactive.'
    Assert ([GlassDeskPanelOrder]::AcceptsAt($front.Handle, ($content.Left + 20), ($content.Top + 20))) 'The first tile does not accept mouse input.'
    $empty = [Activator]::CreateInstance($front.Items.GetType())
    $front.SetItems($empty)
    $front.Redraw()
    Assert (![GlassDeskPanelOrder]::AcceptsAt($front.Handle, ($content.Left + 20), ($content.Top + 20))) 'Blank fence background still consumes mouse input.'
    $setFileDrag = $app.GetType().GetMethod('SetFileDragActive', [Reflection.BindingFlags]'Instance,NonPublic')
    $setFileDrag.Invoke($app, @($true))
    try {
        Assert ([GlassDeskPanelOrder]::AcceptsAt($front.Handle, ($content.Left + 20), ($content.Top + 20))) 'The empty fence cannot receive an Ordo file drop.'
    } finally { $setFileDrag.Invoke($app, @($false)) }
    Assert (![GlassDeskPanelOrder]::AcceptsAt($front.Handle, ($content.Left + 20), ($content.Top + 20))) 'The blank fence did not resume passing mouse input through after a file drag.'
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
    $hover = $base.GetField('hoverGrip', $members)
    $hover.SetValue($front, [Enum]::Parse($hit.ReturnType, 'None'))
    $frame = Get-PanelFrame $front
    foreach ($sample in $points) {
        $point = [Drawing.Point]::new($sample.X, $sample.Y)
        $edge = $hit.Invoke($front, @($point))
        Assert ($edge.ToString() -eq $sample.Edge) "Resize missed $($sample.Edge)."
        $hover.SetValue($front, $edge)
        Assert ((Get-PanelFrame $front) -ceq $frame) "A resize line was painted for $($sample.Edge)."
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

    $testPath = [IO.Path]::Combine([Environment]::GetFolderPath('DesktopDirectory'), ('Ordo-drop-' + [Guid]::NewGuid().ToString('N') + '.txt'))
    $app.Pin($testPath, $back.Id)
    $testData = New-Object Windows.Forms.DataObject
    $testData.SetData([Windows.Forms.DataFormats]::FileDrop, [string[]]@($testPath))
    $area = $front.GetType().GetProperty('Content', $members).GetValue($front, $null)
    $targetPoint = $front.PointToScreen([Drawing.Point]::new(($area.X + 20), ($area.Y + 20)))
    $effects = [Windows.Forms.DragDropEffects]'Copy, Move, Link'
    $drop = [Windows.Forms.DragEventArgs]::new($testData, 0, $targetPoint.X, $targetPoint.Y, $effects, [Windows.Forms.DragDropEffects]::None)
    $front.GetType().GetMethod('OnDragDrop', $members).Invoke($front, @($drop))
    [Windows.Forms.Application]::DoEvents()
    Assert ($drop.Effect -eq [Windows.Forms.DragDropEffects]::Link -and $app.Settings.Pins[$testPath] -eq $front.Id) 'Dropping a desktop file into the empty fence did not reassign it in place.'
    'PASS: Explorer owner, pass-through background, cross-fence drop, stacking, resizing, minimize handling and hide/show.'
} finally {
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
}
