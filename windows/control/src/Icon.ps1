$ErrorActionPreference='Stop'
$dir = Split-Path -Parent $PSScriptRoot
$icoPath=Join-Path $dir 'edualc.ico'
# Rasterize the geometry of edualc/docs/assets/logo.svg at the Windows icon sizes.
Add-Type -AssemblyName System.Drawing
function New-QuadrantPath([float]$x,[float]$y,[float]$w,[float]$h,[float]$radius){
 $path=[Drawing.Drawing2D.GraphicsPath]::new()
 $diameter=2*$radius
 $path.AddArc($x,$y,$diameter,$diameter,180,90)
 $path.AddArc(($x+$w-$diameter),$y,$diameter,$diameter,270,90)
 $path.AddArc(($x+$w-$diameter),($y+$h-$diameter),$diameter,$diameter,0,90)
 $path.AddArc($x,($y+$h-$diameter),$diameter,$diameter,90,90)
 $path.CloseFigure()
 return $path
}
$sizes=@(16,20,24,32,40,48,64,96,128,256)
$items=[Collections.Generic.List[byte[]]]::new()
foreach($sz in $sizes){
 $bmp=[Drawing.Bitmap]::new($sz,$sz,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
 $g=[Drawing.Graphics]::FromImage($bmp)
 $g.Clear([Drawing.Color]::Transparent)
 $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
 $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
 $g.ScaleTransform(($sz/128.0),($sz/128.0))
 $s=New-QuadrantPath 0 0 128 128 30
 $brush=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(128,128),[Drawing.Color]::FromArgb(34,32,29),[Drawing.Color]::FromArgb(20,19,17))
 $g.FillPath($brush,$s)
 $rim=New-QuadrantPath 2 2 124 124 28
 $stroke=[Drawing.Pen]::new([Drawing.Color]::FromArgb(56,217,119,87),2.0)
 $g.DrawPath($stroke,$rim)
 $rays=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(20,20),[Drawing.Point]::new(108,108),[Drawing.Color]::FromArgb(228,134,102),[Drawing.Color]::FromArgb(201,100,66))
 $pen=[Drawing.Pen]::new($rays,8.5)
 $pen.StartCap=$pen.EndCap=[Drawing.Drawing2D.LineCap]::Round
 foreach ($l in @(@(64,24,64,104),@(24,64,104,64),@(36.8,34.4,91.2,93.6),@(92.8,37.6,35.2,90.4),@(48.8,26.8,79.2,101.2),@(27.2,49.6,100.8,78.4))){
    $g.DrawLine($pen,[float](128-$l[0]),[float]$l[1],[float](128-$l[2]),[float]$l[3])
 }
 $hole=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(25,24,22))
 $dot=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(89,217,119,87))
 $g.FillEllipse($hole,53.5,53.5,21,21)
 $g.FillEllipse($dot,60,60,8,8)
 foreach($o in @($g,$s,$brush,$rim,$stroke,$rays,$pen,$hole,$dot)){ $o.Dispose() }
 $buf=[IO.MemoryStream]::new()
 $bmp.Save($buf,[Drawing.Imaging.ImageFormat]::Png)
 $items.Add($buf.ToArray())
 $buf.Dispose();$bmp.Dispose()
}
$b=[IO.BinaryWriter]::new([IO.File]::Open($icoPath,[IO.FileMode]::Create,[IO.FileAccess]::Write))
try {
 $b.Write([uint16]0);$b.Write([uint16]1);$b.Write([uint16]$sizes.Count)
 $offset=6+16*$sizes.Count
 for($i=0;$i -lt $sizes.Count;$i++){
  $side=[byte]($sizes[$i]%256)
  $b.Write($side);$b.Write($side);$b.Write([uint16]0);$b.Write([uint16]1);$b.Write([uint16]32)
  $b.Write([uint32]$items[$i].Length);$b.Write([uint32]$offset)
  $offset+=$items[$i].Length
 }
 foreach($chunk in $items){ $b.Write([byte[]]$chunk) }
} finally {$b.Dispose()}
Get-Item -LiteralPath $icoPath | Select-Object FullName,Length | Format-List
