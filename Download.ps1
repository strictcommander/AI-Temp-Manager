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
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('AlphaTempManager-Download/2.1.0')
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
if ($info.ProductName -notin @('规范Alpha · AI 临时文件管理器','Codex 临时文件管理器') -or !$info.FileVersion) {
    throw '程序的版本信息不符，请勿运行。'
}
Write-Output "已下载 $($info.ProductName) $($info.FileVersion)，程序位于 $file"
Write-Output '请 AI 助手在本次聊天回复中附上下面的提醒并询问两个问题。只提供路径不代表同意写入工作规范。'
Write-Output '启用后在已接入的平台新开对话，照常提问即可。需要提醒时说“依照规范Alpha执行”，等回复结束后按 F5 查看。'
Write-Output '设置规范alpha之前的对话不保证找到全部临时文件。'
Write-Output '临时文件记录保存在哪个文件夹？可以用该平台主目录下的“临时文件记录”，已有设置可沿用原目录。若要改到别处，请提供完整路径。'
Write-Output '是否把规范Alpha写入工作规范中？如同意，请指明平台。接入后按轮登记，不自动删除文件。'
