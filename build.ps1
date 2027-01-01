[CmdletBinding()]
param(
    [string]$OutFile = (Join-Path $PSScriptRoot 'build\CodexTemp.exe'),
    [string]$AssetDir = (Join-Path $PSScriptRoot 'build')
)
$ErrorActionPreference = 'Stop'
$compilerDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $compilerDir 'csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {throw '缺少 64 位 .NET Framework 编译器。'}
$OutFile = [IO.Path]::GetFullPath($OutFile)
$AssetDir = [IO.Path]::GetFullPath($AssetDir)
if ([IO.Path]::GetExtension($OutFile) -ne '.exe' -or (Test-Path -LiteralPath $OutFile)) {
    throw '指定一个新的 EXE 路径，已有文件不会被覆盖。'
}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutFile)) | Out-Null
[IO.Directory]::CreateDirectory($AssetDir) | Out-Null
Add-Type -AssemblyName System.Drawing
# 按系统需要的多种尺寸生成同一枚文件夹图标。
function New-CodexIconFrame([int]$Pixels) {
    $bmp = [Drawing.Bitmap]::new($Pixels,$Pixels,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($Pixels/64.0,$Pixels/64.0)
    $box = [Drawing.Drawing2D.GraphicsPath]::new()
    $box.AddArc(1,1,30,30,180,90)
    $box.AddArc(33,1,30,30,270,90)
    $box.AddArc(33,33,30,30,0,90)
    $box.AddArc(1,33,30,30,90,90)
    $box.CloseFigure()
    $blue = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(35,88,202))
    $sky = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(151,193,255))
    $g.FillPath($blue,$box)
    $g.FillPolygon($sky,[Drawing.Point[]]@([Drawing.Point]::new(12,14),[Drawing.Point]::new(27,14),
        [Drawing.Point]::new(32,19),[Drawing.Point]::new(52,19),[Drawing.Point]::new(52,44),[Drawing.Point]::new(12,44)))
    $g.FillPolygon([Drawing.Brushes]::White,[Drawing.Point[]]@([Drawing.Point]::new(9,23),[Drawing.Point]::new(55,23),
        [Drawing.Point]::new(51,51),[Drawing.Point]::new(13,51)))
    # 小写希腊字母 α，使用同一组曲线生成图标的所有尺寸。
    $pen = [Drawing.Pen]::new($blue,4.2)
    $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
    $g.DrawBeziers($pen,[Drawing.PointF[]]@(
        [Drawing.PointF]::new(43,29),
        [Drawing.PointF]::new(41,34.5), [Drawing.PointF]::new(38.4,39), [Drawing.PointF]::new(34.6,42.7),
        [Drawing.PointF]::new(30.1,47.1), [Drawing.PointF]::new(23,46), [Drawing.PointF]::new(22,39.8),
        [Drawing.PointF]::new(20.9,33.5), [Drawing.PointF]::new(24.9,28.4), [Drawing.PointF]::new(30,28.4),
        [Drawing.PointF]::new(36.3,28.4), [Drawing.PointF]::new(36.8,34.6), [Drawing.PointF]::new(38.1,40.3),
        [Drawing.PointF]::new(39,43.6), [Drawing.PointF]::new(40.4,45.8), [Drawing.PointF]::new(43.2,44.6)))
    $ms = [IO.MemoryStream]::new()
    $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    foreach ($item in @($ms,$pen,$sky,$blue,$box,$g,$bmp)) {$item.Dispose()}
    return ,$bytes
}
$iconPath=Join-Path $AssetDir ('folder-'+[guid]::NewGuid().ToString('N')+'.ico')
$sizes = @(16,24,32,48,64,128,256)
$frames = [Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {$frames.Add((New-CodexIconFrame $size))}
$writer = [IO.BinaryWriter]::new([IO.File]::Open($iconPath,[IO.FileMode]::CreateNew))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $begin = 6+16*$sizes.Count
    for ($n=0;$n -lt $sizes.Count;$n++){
        $side = [byte]($sizes[$n] % 256)
        $writer.Write($side)
        $writer.Write($side)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$frames[$n].Length)
        $writer.Write([int]$begin)
        $begin += $frames[$n].Length
    }
    foreach ($frame in $frames) {$writer.Write([byte[]]$frame)}
} finally {$writer.Dispose()}
$refs = @('System.dll','System.Core.dll','System.Web.Extensions.dll','System.Xaml.dll','System.Windows.Forms.dll',
    'System.Drawing.dll','WPF\WindowsBase.dll','WPF\PresentationFramework.dll','WPF\PresentationCore.dll') |
    ForEach-Object { '/reference:'+(Join-Path $compilerDir $_) }
$resources = @('Theme.xaml','Main.xaml','Review.xaml','Setup.xaml','Guide.xaml','DshRead.js','OpenCode.js') | ForEach-Object { '/resource:'+(Join-Path $PSScriptRoot $_)+','+$_ }
$sources = @('Files.cs','Records.cs','Timeline.cs','Attribution.cs','Jobs.cs','Alpha.cs','Catalog.cs','Removal.cs','Audit.cs','Tree.cs',
    'Platforms.cs','Bridge.cs','Dsh.cs','Hooks.cs','Integration.cs','Storage.cs','Setup.cs','Guide.cs','Desktop.cs','Review.cs','Program.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
$manifest=Join-Path $PSScriptRoot 'app.manifest'
& $compiler /nologo /target:winexe /platform:x64 /debug- /optimize+ /warnaserror+ /codepage:65001 /main:CodexTemp.Program "/win32icon:$iconPath" "/win32manifest:$manifest" "/out:$OutFile" @refs @resources @sources
if ($LASTEXITCODE -ne 0) {throw '编译失败。'}
Get-Item -LiteralPath $OutFile | Select-Object FullName,Length
