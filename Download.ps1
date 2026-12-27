[CmdletBinding()]
param(
    [string]$DestinationDirectory = (Get-Location).Path
)
$ErrorActionPreference = 'Stop'

# 只下载程序。记录目录由使用者另行指定，此脚本不会启动 EXE 或修改全局规则。
$folder = Get-Item -LiteralPath $DestinationDirectory
if ($folder -isnot [IO.DirectoryInfo]) {throw '请指定已存在的本地程序目录。'}
$file = Join-Path $folder.FullName 'CodexTemp.exe'
if (Test-Path -LiteralPath $file) {throw "文件已存在，未覆盖。请另选程序目录。$file"}

Add-Type -AssemblyName System.Net.Http
$uri = 'https://github.com/strictcommander/Codex-Temp-Manager/releases/latest/download/CodexTemp.exe'
$client = [Net.Http.HttpClient]::new()
try {
    $client.Timeout = [TimeSpan]::FromSeconds(90)
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('CodexTempManager-Download/1.2')
    $response = $client.GetAsync($uri).GetAwaiter().GetResult()
    try {
        [void]$response.EnsureSuccessStatusCode()
        $source = $response.RequestMessage.RequestUri
        if ($source.Scheme -ne 'https' -or ($source.Host -ne 'github.com' -and !$source.Host.EndsWith('.githubusercontent.com'))) {
            throw '下载地址与预期的 GitHub 发布地址不符。'
        }
        $data = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        if ($data.Length -lt 512 -or $data[0] -ne 77 -or $data[1] -ne 90) {throw '未收到 Windows 程序。'}
        $stream = [IO.File]::Open($file,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try {$stream.Write($data,0,$data.Length); $stream.Flush($true)} finally {$stream.Dispose()}
    } finally {$response.Dispose()}
} finally {$client.Dispose()}

$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($file)
if ($info.ProductName -ne 'Codex 临时文件管理器' -or !$info.FileVersion) {
    throw '程序的版本信息不符，请勿运行。'
}
Write-Output "已下载 Codex 临时文件管理器 $($info.FileVersion)，程序位于 $file"
Write-Output '请 AI 助手在本次回复中向用户说明并直接询问以下两句，等用户回答后再配置。'
Write-Output '设置规范alpha之前的对话不保证找到全部临时文件。'
Write-Output '你希望把规范Alpha的临时文件记录保存在哪个文件夹？请提供完整路径。'
