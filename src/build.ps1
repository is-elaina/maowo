param(
    [string]$OutputDir = 'D:\jieasuo\012'
)

$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$build = Join-Path $src 'build'
$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $net 'csc.exe'
$ver = '1.1.1'
New-Item -ItemType Directory -Path $build -Force | Out-Null

$commonArgs = @(
    '/nologo', '/platform:anycpu', '/optimize+',
    "/win32icon:$src\assets\icon.ico",
    "/win32manifest:$src\app.manifest",
    "/r:$net\WPF\PresentationCore.dll",
    "/r:$net\WPF\PresentationFramework.dll",
    "/r:$net\WPF\WindowsBase.dll",
    "/r:$net\System.Xaml.dll",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:Microsoft.CSharp.dll'
)

$installerArgs = $commonArgs + @(
    "/r:$net\System.IO.Compression.dll",
    "/r:$net\System.IO.Compression.FileSystem.dll",
    "/r:$net\System.IO.Compression.ZipFile.dll"
)

$mainFiles = Get-ChildItem -LiteralPath $src -Filter '*.cs' | ForEach-Object { $_.FullName }
& $csc @commonArgs /target:winexe "/out:$build\猫窝.exe" /r:System.Web.Extensions.dll /r:Microsoft.VisualBasic.dll $mainFiles
if ($LASTEXITCODE -ne 0) { throw '主程序编译失败' }
$buildAssets = Join-Path $build 'assets'
if (Test-Path -LiteralPath $buildAssets) { Remove-Item -LiteralPath $buildAssets -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $src 'assets') -Destination $build -Recurse -Force
$buildTools = Join-Path $build 'tools'
if (Test-Path -LiteralPath $buildTools) { Remove-Item -LiteralPath $buildTools -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $src 'tools') -Destination $build -Recurse -Force

$payload = Join-Path $build 'payload.zip'
if (Test-Path -LiteralPath $payload) { Remove-Item -LiteralPath $payload -Force }
$stage = Join-Path $build '_payload_stage'
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $build '猫窝.exe') -Destination $stage -Force
Copy-Item -LiteralPath (Join-Path $build 'assets') -Destination $stage -Recurse -Force
Copy-Item -LiteralPath (Join-Path $build 'tools') -Destination $stage -Recurse -Force
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stage, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false, [System.Text.Encoding]::UTF8)
Remove-Item -LiteralPath $stage -Recurse -Force

$installer = Join-Path $build "猫窝_安装_v$ver.exe"
& $csc @installerArgs /target:winexe "/out:$installer" "/resource:$payload,CatNest.Payload" (Join-Path $src 'installer_src\Installer.cs') (Join-Path $src 'ShellMenu.cs') (Join-Path $src 'AssemblyInfo.cs')
if ($LASTEXITCODE -ne 0) { throw '安装器编译失败' }

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$portable = Join-Path $OutputDir '猫窝_便携版'
New-Item -ItemType Directory -Path $portable -Force | Out-Null
Copy-Item -LiteralPath $installer -Destination (Join-Path $OutputDir "猫窝_安装_v$ver.exe") -Force
Copy-Item -LiteralPath (Join-Path $build '猫窝.exe') -Destination (Join-Path $portable '猫窝.exe') -Force
Copy-Item -LiteralPath (Join-Path $build '猫窝.exe') -Destination (Join-Path $portable 'uninstall.exe') -Force
$portableAssets = Join-Path $portable 'assets'
if (Test-Path -LiteralPath $portableAssets) { Remove-Item -LiteralPath $portableAssets -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $build 'assets') -Destination $portable -Recurse -Force
$portableTools = Join-Path $portable 'tools'
if (Test-Path -LiteralPath $portableTools) { Remove-Item -LiteralPath $portableTools -Recurse -Force }
Copy-Item -LiteralPath (Join-Path $build 'tools') -Destination $portable -Recurse -Force
$portableZip = Join-Path $OutputDir '猫窝_便携版.zip'
if (Test-Path -LiteralPath $portableZip) { Remove-Item -LiteralPath $portableZip -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $portable, $portableZip, [System.IO.Compression.CompressionLevel]::Optimal, $false, [System.Text.Encoding]::UTF8)

Write-Output "输出完成：$OutputDir"
