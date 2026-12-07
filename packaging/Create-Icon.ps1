param([Parameter(Mandatory)][string]$InputFile,[Parameter(Mandatory)][string]$OutputFile,[string]$PreviewFile='')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$image=[Drawing.Image]::FromFile($InputFile)
$sizes=@(16,24,32,48,64,128,256)
$images=[Collections.Generic.List[byte[]]]::new()
try{foreach($size in $sizes){
    # Supersample the alpha mask so the 16/24/32px tray sizes retain smooth corners.
    $renderSize=$size*4
    $large=[Drawing.Bitmap]::new($renderSize,$renderSize)
    $g=[Drawing.Graphics]::FromImage($large)
    $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $path=[Drawing.Drawing2D.GraphicsPath]::new()
    $diameter=[single]($renderSize*.44)
    $edge=[single]($renderSize-1)
    $path.AddArc(0,0,$diameter,$diameter,180,90)
    $path.AddArc($edge-$diameter,0,$diameter,$diameter,270,90)
    $path.AddArc($edge-$diameter,$edge-$diameter,$diameter,$diameter,0,90)
    $path.AddArc(0,$edge-$diameter,$diameter,$diameter,90,90)
    $path.CloseFigure()
    $g.SetClip($path)
    $g.DrawImage($image,0,0,$renderSize,$renderSize)
    $g.Dispose();$path.Dispose()
    $bitmap=[Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.DrawImage($large,0,0,$size,$size)
    $stream=[IO.MemoryStream]::new()
    $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $images.Add($stream.ToArray())
    if($size-eq256 -and $PreviewFile){$bitmap.Save($PreviewFile,[Drawing.Imaging.ImageFormat]::Png)}
    $stream.Dispose();$g.Dispose();$bitmap.Dispose();$large.Dispose()
}}finally{$image.Dispose()}
$writer=[IO.BinaryWriter]::new([IO.File]::Create($OutputFile))
try{
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$sizes.Count);$offset=6+16*$sizes.Count
    for($i=0;$i-lt$sizes.Count;$i++){
        $dimension=if($sizes[$i]-eq256){0}else{$sizes[$i]}
        $writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0)
        $writer.Write([uint16]1);$writer.Write([uint16]32)
        $writer.Write([uint32]$images[$i].Length);$writer.Write([uint32]$offset);$offset+=$images[$i].Length
    }
    foreach($bytes in $images){$writer.Write($bytes)}
}finally{$writer.Dispose()}
