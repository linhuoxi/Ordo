# Verify the visible tile image path using a real image and an isolated preview dispatcher.
param([switch]$Staged)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$binary = if ($Staged) { 'build\staging\Ordo.exe' } else { 'build\Ordo.exe' }
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $project $binary))
$appType = $assembly.GetType('GlassDesk.App')
$app = [Activator]::CreateInstance($appType, [object[]]@($true))
$folder = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('ordo-render-' + [guid]::NewGuid().ToString('N'))))
$path = [IO.Path]::Combine($folder.FullName, 'Photo.png')
$portrait = [IO.Path]::Combine($folder.FullName, 'Camera.jpg')
$shortcut = [IO.Path]::Combine($folder.FullName, 'Admin.lnk')
$members = [Reflection.BindingFlags]'Instance,NonPublic'

function Assert($condition, $message) { if (!$condition) { throw $message } }

try {
    $app.StartPreview($true)
    $normalizer = $assembly.GetType('GlassDesk.Native').GetMethod('NormalizeShellAlpha', [Reflection.BindingFlags]'Static,NonPublic')
    $pixels = [byte[]]@(255,64,128,0, 20,30,40,80, 255,100,0,128)
    $data = [Drawing.Imaging.BitmapData]::new()
    $data.Stride = $pixels.Length
    $data.Scan0 = [Runtime.InteropServices.Marshal]::AllocHGlobal($pixels.Length)
    try {
        [Runtime.InteropServices.Marshal]::Copy($pixels, 0, $data.Scan0, $pixels.Length)
        Assert ($normalizer.Invoke($null, [object[]]@($data,3,1))) 'Shell alpha was not detected.'
        [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
        Assert (($pixels -join ',') -ceq '0,0,0,0,20,30,40,80,128,50,0,128') 'Shell icon edges still contain invalid premultiplied colors.'
    } finally { [Runtime.InteropServices.Marshal]::FreeHGlobal($data.Scan0) }
    $preview = [Drawing.Bitmap]::new(240, 120)
    $graphics = [Drawing.Graphics]::FromImage($preview)
    try {
        $graphics.Clear([Drawing.Color]::Red)
        $graphics.FillRectangle([Drawing.Brushes]::Green, 120, 0, 120, 120)
        $graphics.FillRectangle([Drawing.Brushes]::Blue, 0, 80, 240, 40)
        $preview.Save($path, [Drawing.Imaging.ImageFormat]::Png)
        $jpeg = [IO.MemoryStream]::new()
        try {
            $preview.Save($jpeg, [Drawing.Imaging.ImageFormat]::Jpeg)
            $jpegBytes = $jpeg.ToArray()
            # Insert EXIF orientation 6 (stored landscape, displayed 90 degrees clockwise).
            $exif = [byte[]](0xff,0xe1,0,34,69,120,105,102,0,0,73,73,42,0,8,0,0,0,
                1,0,18,1,3,0,1,0,0,0,6,0,0,0,0,0,0,0)
            [IO.File]::WriteAllBytes($portrait, [byte[]]($jpegBytes[0..1] + $exif + $jpegBytes[2..($jpegBytes.Length - 1)]))
        } finally { $jpeg.Dispose() }
    } finally { $graphics.Dispose(); $preview.Dispose() }

    $app.Settings.FenceTransparency = 45
    $app.Settings.ShowFenceShadow = $false
    $fence = $app.DesktopFences() | Where-Object Id -eq 'cat.images' | Select-Object -First 1
    $fence.SetPanelBounds([Drawing.Rectangle]::new(100, 100, 340, 200))
    $hover = $fence.GetType().GetField('hover', $members)
    $normal = $fence.RenderBitmap()
    $hover.SetValue($fence, 0)
    $highlighted = $fence.RenderBitmap()
    try {
        $plainAlpha = $normal.GetPixel(34, 67).A
        $highlightAlpha = $highlighted.GetPixel(34, 67).A
        Assert ($plainAlpha -lt $highlightAlpha -and $highlightAlpha -lt 255) 'Hover made the transparent tile opaque.'
        Assert ($normal.GetPixel(10, 90).A -eq 0) 'Turning the shadow off still drew outside the box.'
    } finally { $normal.Dispose(); $highlighted.Dispose() }

    $opacity = $fence.GetType().GetProperty('PanelOpacity', $members)
    $mouseOver = $fence.GetType().BaseType.GetField('hoverWanted',$members)
    $app.Settings.WholeFenceTransparency = 40
    Assert ($opacity.GetValue($fence,$null) -eq 153) 'The whole box transparency did not affect the layer alpha.'
    $app.Settings.OpaqueFenceOnHover = $true
    $mouseOver.SetValue($fence,$true)
    Assert ($opacity.GetValue($fence,$null) -eq 255) 'Hover did not restore the whole box alpha.'

    $dispatcher = [Windows.Forms.Control]::new()
    $null = $dispatcher.Handle
    $appType.GetField('invoker', $members).SetValue($app, $dispatcher)
    $item = [Activator]::CreateInstance($assembly.GetType('GlassDesk.DesktopItem'), [object[]]@($path.PSObject.BaseObject,$false))
    Assert ($null -eq $app.FileTileImage($item, $fence)) 'The first frame waited for a thumbnail.'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        [Windows.Forms.Application]::DoEvents()
        $image = $app.FileTileImage($item, $fence)
        if (!$image) { Start-Sleep -Milliseconds 15 }
    } while (!$image -and $watch.ElapsedMilliseconds -lt 4000)
    Assert ($null -ne $image) 'The image worker did not produce a thumbnail.'
    $left = $image.GetPixel([int]($image.Width * 0.25), [int]($image.Height * 0.2))
    $right = $image.GetPixel([int]($image.Width * 0.75), [int]($image.Height * 0.2))
    $bottom = $image.GetPixel([int]($image.Width * 0.25), [int]($image.Height * 0.8))
    Assert ($left.R -gt 180 -and $bottom.B -gt 180) 'The photo thumbnail is upside down.'
    Assert ($right.G -gt 90 -and $image.Width -eq 128 -and $image.Height -eq 64) 'The tile used a generic icon or warped the image.'
    $edge = $image.GetPixel(2, 2)
    Assert ($edge.R -gt 180 -and $edge.G -lt 20 -and $edge.B -lt 20) 'The thumbnail had an extra frame.'

    $native = $assembly.GetType('GlassDesk.Native')
    $rotated = $native.GetMethod('GetImageThumbnail').Invoke($null, [object[]]@($portrait.PSObject.BaseObject))
    Assert ($rotated -ne $null) 'The camera JPEG was not decoded.'
    try {
        Assert ($rotated.Width -eq 64 -and $rotated.Height -eq 128 -and $rotated.GetPixel(8, 30).B -gt 180) 'The camera orientation was ignored.'
    } finally { $rotated.Dispose() }

    $cache = $native.GetMethod('GetCachedThumbnail', [Reflection.BindingFlags]'Static,NonPublic')
    $shell = $cache.Invoke($null, [object[]]@($path.PSObject.BaseObject,128))
    if ($shell) {
        try {
            $shellTop = $shell.GetPixel([int]($shell.Width * 0.25), [int]($shell.Height * 0.2))
            $shellBottom = $shell.GetPixel([int]($shell.Width * 0.25), [int]($shell.Height * 0.8))
            Assert ($shellTop.R -gt 180 -and $shellBottom.B -gt 180) "The raw Windows thumbnail was flipped or framed. ${shellTop}, ${shellBottom}, $($shell.Width)x$($shell.Height)"
        } finally { $shell.Dispose() }
    }

    $watch.Restart()
    do {
        [Windows.Forms.Application]::DoEvents()
        $background = $app.FenceBackground($path)
        if (!$background) { Start-Sleep -Milliseconds 15 }
    } while (!$background -and $watch.ElapsedMilliseconds -lt 4000)
    Assert ($background -ne $null -and [object]::ReferenceEquals($background, $app.FenceBackground($path))) 'The background image was not shared and cached.'
    $style = $app.Settings.FenceStyle
    $option = $assembly.GetType('GlassDesk.FenceOption')
    $style.Set([Enum]::Parse($option,'BackgroundImage'),$path)
    $withImage = $fence.RenderBitmap()
    try { Assert ($withImage.GetPixel(19,105).R -gt $withImage.GetPixel(19,105).G) 'The chosen background image was not rendered.' }
    finally { $withImage.Dispose() }
    $style.Set([Enum]::Parse($option,'IconsOnly'),'1')
    $fence.SetPanelBounds([Drawing.Rectangle]::new(100, 100, 340, 200))
    $tileHeight = $fence.GetType().GetProperty('TileH', $members).GetValue($fence, $null)
    Assert ($tileHeight -lt 60) 'The icon-only layout kept the file label spacing.'

    $link = New-Object byte[] 76
    $link[0] = 0x4c
    $link[21] = 0x20
    [IO.File]::WriteAllBytes($shortcut, $link)
    $elevation = $assembly.GetType('GlassDesk.Native').GetMethod('HasElevationBadge')
    Assert ($elevation.Invoke($null, [object[]]@($shortcut.PSObject.BaseObject, '.lnk'))) 'An elevated shortcut did not get classified for a shield.'
    $link[21] = 0
    [IO.File]::WriteAllBytes($shortcut, $link)
    Assert (!$elevation.Invoke($null, [object[]]@($shortcut.PSObject.BaseObject, '.lnk'))) 'An ordinary shortcut was given a shield.'
    'PASS: background and thumbnail loading, shared image cache, translucent hover, icon-only spacing and elevation badge detection.'
} finally {
    if ($item) { $item.Dispose() }
    foreach ($window in $app.Windows) { $window.Dispose() }
    $app.Dispose()
    if ($dispatcher) { $dispatcher.Dispose() }
    [IO.File]::Delete($path)
    [IO.File]::Delete($portrait)
    [IO.File]::Delete($shortcut)
    $folder.Delete()
}
