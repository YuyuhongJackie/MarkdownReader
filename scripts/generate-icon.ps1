param(
    [string]$OutputIcon = "src\MarkdownReader.App\Assets\MarkdownReader.ico",
    [string]$OutputPreview = "assets\icons\markdown-reader-512.png"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function New-RoundedRectanglePath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )

    $diameter = $Radius * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($X, $Y, $diameter, $diameter, 180, 90)
    $path.AddArc($X + $Width - $diameter, $Y, $diameter, $diameter, 270, 90)
    $path.AddArc($X + $Width - $diameter, $Y + $Height - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc($X, $Y + $Height - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconBitmap {
    param([int]$Size)

    $bitmap = New-Object System.Drawing.Bitmap $Size, $Size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.ScaleTransform($Size / 256.0, $Size / 256.0)

        $tileBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml("#0A7F6B"))
        $tileBorder = New-Object System.Drawing.Pen ([System.Drawing.ColorTranslator]::FromHtml("#086A5B")), 2
        $tilePath = New-RoundedRectanglePath 13 13 230 230 53
        try {
            $graphics.FillPath($tileBrush, $tilePath)
            $graphics.DrawPath($tileBorder, $tilePath)
        }
        finally {
            $tilePath.Dispose()
            $tileBorder.Dispose()
            $tileBrush.Dispose()
        }

        $pageBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml("#FFFDF7"))
        $pagePath = New-RoundedRectanglePath 70 47 116 162 13
        try {
            $graphics.FillPath($pageBrush, $pagePath)
        }
        finally {
            $pagePath.Dispose()
            $pageBrush.Dispose()
        }

        $foldBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml("#E9A23B"))
        try {
            $graphics.FillPolygon($foldBrush, @(
                (New-Object System.Drawing.PointF 156, 47),
                (New-Object System.Drawing.PointF 186, 47),
                (New-Object System.Drawing.PointF 186, 77)
            ))
        }
        finally {
            $foldBrush.Dispose()
        }

        $markColor = [System.Drawing.ColorTranslator]::FromHtml("#0A7F6B")
        $foldLine = New-Object System.Drawing.Pen $markColor, 3
        $linePen = New-Object System.Drawing.Pen $markColor, 9
        $arrowPen = New-Object System.Drawing.Pen $markColor, 13
        try {
            $linePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $linePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            $arrowPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $arrowPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            $arrowPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

            $graphics.DrawLine($foldLine, 156, 47, 156, 77)
            $graphics.DrawLine($foldLine, 156, 77, 186, 77)
            $graphics.DrawLine($linePen, 93, 101, 163, 101)
            $graphics.DrawLine($linePen, 93, 125, 140, 125)
            $graphics.DrawLines($arrowPen, @(
                (New-Object System.Drawing.PointF 98, 153),
                (New-Object System.Drawing.PointF 128, 182),
                (New-Object System.Drawing.PointF 158, 153)
            ))
        }
        finally {
            $arrowPen.Dispose()
            $linePen.Dispose()
            $foldLine.Dispose()
        }
    }
    finally {
        $graphics.Dispose()
    }

    return $bitmap
}

$iconSizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @()

foreach ($size in $iconSizes) {
    $bitmap = New-IconBitmap -Size $size
    $stream = New-Object System.IO.MemoryStream
    try {
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        $images += ,$stream.ToArray()
    }
    finally {
        $stream.Dispose()
        $bitmap.Dispose()
    }
}

$iconDirectory = Split-Path -Parent $OutputIcon
if ($iconDirectory) {
    New-Item -ItemType Directory -Force -Path $iconDirectory | Out-Null
}

$file = [System.IO.File]::Open($OutputIcon, [System.IO.FileMode]::Create)
$writer = New-Object System.IO.BinaryWriter $file
try {
    $writer.Write([UInt16]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]$iconSizes.Count)

    $offset = 6 + (16 * $iconSizes.Count)
    for ($index = 0; $index -lt $iconSizes.Count; $index++) {
        $size = $iconSizes[$index]
        $writer.Write([byte]($(if ($size -eq 256) { 0 } else { $size })))
        $writer.Write([byte]($(if ($size -eq 256) { 0 } else { $size })))
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]32)
        $writer.Write([UInt32]$images[$index].Length)
        $writer.Write([UInt32]$offset)
        $offset += $images[$index].Length
    }

    foreach ($image in $images) {
        $writer.Write($image)
    }
}
finally {
    $writer.Dispose()
    $file.Dispose()
}

$previewDirectory = Split-Path -Parent $OutputPreview
if ($previewDirectory) {
    New-Item -ItemType Directory -Force -Path $previewDirectory | Out-Null
}

$preview = New-IconBitmap -Size 512
try {
    $preview.Save($OutputPreview, [System.Drawing.Imaging.ImageFormat]::Png)
}
finally {
    $preview.Dispose()
}

Write-Output "Icon: $OutputIcon"
Write-Output "Preview: $OutputPreview"
