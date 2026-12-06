Add-Type -AssemblyName System.Drawing

function New-IconPngBytes([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($size * 0.06)
    $box = [float]($size - $pad * 2)
    $radius = [float]($size * 0.24)

    # Rounded dark-blue shield square background
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $box - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $box - $d, $pad + $box - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $box - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)),
        (New-Object System.Drawing.PointF($size, $size)),
        [System.Drawing.Color]::FromArgb(255, 15, 23, 42),
        [System.Drawing.Color]::FromArgb(255, 30, 58, 138)
    )
    $g.FillPath($bgBrush, $path)

    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(180, 59, 130, 246), [Math]::Max(1.0, $size * 0.04))
    $g.DrawPath($borderPen, $path)

    # Padlock shackle
    $shackleW = [float]($size * 0.30)
    $shackleH = [float]($size * 0.28)
    $shackleX = [float](($size - $shackleW) / 2.0)
    $shackleY = [float]($size * 0.22)
    $shackleStroke = [Math]::Max(1.6, $size * 0.075)
    $shacklePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 56, 189, 248), $shackleStroke)
    $g.DrawArc($shacklePen, $shackleX, $shackleY, $shackleW, $shackleH, 180, 180)
    $g.DrawLine($shacklePen, $shackleX, $shackleY + $shackleH * 0.5, $shackleX, $size * 0.50)
    $g.DrawLine($shacklePen, $shackleX + $shackleW, $shackleY + $shackleH * 0.5, $shackleX + $shackleW, $size * 0.50)

    # Padlock body
    $bodyW = [float]($size * 0.48)
    $bodyH = [float]($size * 0.36)
    $bodyX = [float](($size - $bodyW) / 2.0)
    $bodyY = [float]($size * 0.44)
    $bodyBottom = [float]($bodyY + $bodyH)
    $bodyBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF($bodyX, $bodyY)),
        (New-Object System.Drawing.PointF($bodyX, $bodyBottom)),
        [System.Drawing.Color]::FromArgb(255, 52, 211, 153),
        [System.Drawing.Color]::FromArgb(255, 16, 185, 129)
    )
    $g.FillRectangle($bodyBrush, $bodyX, $bodyY, $bodyW, $bodyH)

    # Keyhole
    $holeR = [Math]::Max(2.0, $size * 0.09)
    $holeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 15, 23, 42))
    $g.FillEllipse($holeBrush, ($size - $holeR) / 2.0, $bodyY + ($bodyH - $holeR) / 2.0, $holeR, $holeR)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()

    $ms.Dispose()
    $holeBrush.Dispose()
    $bodyBrush.Dispose()
    $shacklePen.Dispose()
    $borderPen.Dispose()
    $bgBrush.Dispose()
    $path.Dispose()
    $g.Dispose()
    $bmp.Dispose()
    return ,$bytes
}

$outIco = Join-Path $PSScriptRoot "app.ico"
$sizes = @(16, 32, 48, 256)
$frames = @()
foreach ($s in $sizes) {
    $frames += ,(New-IconPngBytes $s)
}

$fs = [System.IO.File]::Open($outIco, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR header
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $data = $frames[$i]
    $dimByte = if ($s -ge 256) { [byte]0 } else { [byte]$s }
    $bw.Write($dimByte)
    $bw.Write($dimByte)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}

for ($i = 0; $i -lt $sizes.Count; $i++) {
    $bw.Write($frames[$i])
}

$bw.Flush()
$bw.Dispose()
$fs.Dispose()
Write-Output "Generated $outIco"
