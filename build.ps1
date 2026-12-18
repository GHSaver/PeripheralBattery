# 外设电量 - 一键构建脚本（使用 Windows 自带的 .NET Framework 4.x 编译器，无需安装额外 SDK）
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$out = Join-Path $root 'PeripheralBattery.exe'
$manifest = Join-Path $root 'app.manifest'
$icon = Join-Path $root 'app.ico'

$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 .NET Framework 编译器: $csc" }

$winmd = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\UnionMetadata' -Recurse -Filter 'Windows.winmd' -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -notmatch '\\Facade\\' } |
    Sort-Object Length -Descending | Select-Object -First 1
if (-not $winmd) { throw '找不到 Windows.winmd（需要安装 Windows 10/11 SDK 的 UnionMetadata 元数据）。' }

$files = Get-ChildItem $src -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }

$argsList = @(
    '/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/codepage:65001', '/utf8output',
    "/win32manifest:$manifest", "/win32icon:$icon", "/out:$out",
    "/r:$($winmd.FullName)",
    "/r:$fx\System.dll",
    "/r:$fx\System.Core.dll",
    "/r:$fx\System.Drawing.dll",
    "/r:$fx\System.Windows.Forms.dll",
    "/r:$fx\System.Runtime.dll",
    "/r:$fx\System.Runtime.WindowsRuntime.dll",
    "/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll"
)
$argsList += $files

& $csc @argsList
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }
Write-Output "构建成功: $out"
Get-Item $out | Select-Object FullName, Length, LastWriteTime | Format-List
