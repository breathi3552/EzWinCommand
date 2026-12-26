#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Output = (Join-Path $PSScriptRoot 'artifacts/EzWinCommand'),
    [switch]$Portable
)

$ErrorActionPreference = 'Stop'
$sdk = Get-Command dotnet -All -CommandType Application |
    Where-Object { Test-Path (Join-Path (Split-Path $_.Source) 'sdk/8.*') } |
    Select-Object -First 1
if (!$sdk) { throw '请安装 .NET 8 SDK 并将它添加至 PATH。' }
$root = [IO.Path]::GetFullPath($Output, $PWD.ProviderPath)
if (Test-Path $root) {
    if (Get-ChildItem -LiteralPath $root -Force | Select-Object -First 1) {
        throw "发布目录必须为空，避免覆盖已有程序或便携数据。请用 -Output 指定新目录：$root"
    }
}

function Publish-Component([string]$Project, [string]$Directory, [switch]$SingleFile) {
    $path = Join-Path $PSScriptRoot "src/$Project/$Project.csproj"
    $options = @('publish', $path, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $Directory, '-p:DebugType=None')
    if ($SingleFile) { $options += '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true' }
    & $sdk.Source @options
    if ($LASTEXITCODE -ne 0) { throw "$Project 发布失败。" }
}

Publish-Component 'EzWin.Launcher' $root -SingleFile
Publish-Component 'EzWin.Host' (Join-Path $root 'host')
Publish-Component 'EzWin.Desktop' (Join-Path $root 'desktop')
foreach ($file in @('EzWinCommand.exe', 'host/EzWin.Host.exe', 'desktop/EzWin.Desktop.exe', 'desktop/resources.pri')) {
    if (!(Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) { throw "发行文件缺失：$file" }
}
$plugins = Join-Path $root 'host/bundled-plugins'
foreach ($id in @('audio-device', 'media-playback', 'oled-screen-saver', 'application-launcher', 'esports-mode')) {
    $package = Join-Path $plugins "ezwin.$id"
    $manifest = Get-Content -Raw -LiteralPath (Join-Path $package 'plugin.json') | ConvertFrom-Json
    if ($manifest.id -ne "ezwin.$id" -or !(Test-Path -LiteralPath (Join-Path $package $manifest.entryAssembly) -PathType Leaf)) {
        throw "内置插件不完整：$id"
    }
}
if ($Portable) { New-Item -ItemType File -Path (Join-Path $root 'portable.marker') | Out-Null }
Write-Output "发布完成：$root/EzWinCommand.exe"
