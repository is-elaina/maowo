# 独立版「音乐解密工具」打包脚本（Win7 兼容：Python 3.8.10 + Go 1.20 启动器 + 应用本地 UCRT）
#
# 依赖的离线素材（放在 -WorkDir 下，均由官方包解出）：
#   embed-amd64/ embed-win32/      python-3.8.10-embed-amd64.zip / embed-win32.zip 解压结果
#   msi-amd64/a0, msi-amd64/a16/   python-3.8.10-amd64.exe 里抽出的 ucrt(MSI a0) 与 tcltk(MSI a16)
#   msi-win32/a0, msi-win32/a16/   python-3.8.10-win32.exe 里抽出的同名组件
#   go/go/bin/go.exe               go1.20.14.windows-amd64.zip 解压结果（最后支持 Win7 的 Go）
# 生成：
#   <OutputRoot>\音乐解密工具\         x64（Win7 SP1+ 64 位 / Win10 / Win11）
#   <OutputRoot>\音乐解密工具_32位\    x86（32 位 Win7 / 32 位 Win10）
param(
    [string]$WorkDir = 'D:\jieasuo\012\_work',
    [string]$OutputRoot = 'D:\jieasuo\012\独立版'
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot

function Copy-EmbedBase([string]$arch, [string]$dest) {
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    $src = Join-Path $WorkDir "embed-$arch"
    Copy-Item -Path (Join-Path $src '*') -Destination $dest -Recurse -Force
    Remove-Item -LiteralPath (Join-Path $dest 'python38._pth') -Force -ErrorAction SilentlyContinue   # 去掉隔离模式，允许 PYTHONUTF8 / 正常 sys.path
    Remove-Item -LiteralPath (Join-Path $dest 'python.cat') -Force -ErrorAction SilentlyContinue
    $ucrt = Join-Path $WorkDir "msi-$arch\a0"                                                        # 微软签名 UCRT，Win7 应用本地部署
    Get-ChildItem -LiteralPath $ucrt -Filter '*.dll' | Copy-Item -Destination $dest -Force
}

function Remove-IfExists([string]$dest, [string[]]$names) {
    foreach ($n in $names) {
        $p = Join-Path $dest $n
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Recurse -Force }
    }
}

function Build-Full([string]$arch, [string]$dest) {
    Copy-EmbedBase $arch $dest
    $tk = Join-Path $WorkDir "msi-$arch\a16"
    Copy-Item -LiteralPath (Join-Path $tk 'DLLs\_tkinter.pyd'), (Join-Path $tk 'DLLs\tcl86t.dll'), (Join-Path $tk 'DLLs\tk86t.dll') -Destination $dest -Force
    Copy-Item -LiteralPath (Join-Path $tk 'Lib\tkinter') -Destination $dest -Recurse -Force
    Remove-IfExists (Join-Path $dest 'tkinter') @('test', 'idle_test')
    Copy-Item -LiteralPath (Join-Path $tk 'tcl') -Destination $dest -Recurse -Force
    $tcl = Join-Path $dest 'tcl'
    Remove-IfExists $tcl @('tix8.4.3', 'nmake', 'dde1.4', 'reg1.3')
    Remove-IfExists (Join-Path $tcl 'tk8.6') @('demos', 'images')
    Remove-IfExists (Join-Path $tcl 'tcl8.6') @('tzdata', 'opt0.4', 'http1.0')
    Remove-IfExists (Join-Path $tcl 'tcl8') @('8.4', '8.5')
}

function Build-Launcher([string]$arch, [string]$outFile) {
    $go = Join-Path $WorkDir 'go\go\bin\go.exe'
    $env:GOCACHE = Join-Path $WorkDir 'gocache'
    $env:CGO_ENABLED = '0'
    $env:GOARCH = if ($arch -eq 'win32') { '386' } else { $arch }
    Push-Location (Join-Path $here 'launcher')
    try {
        & $go build -trimpath -ldflags '-H windowsgui -s -w' -o $outFile .
        if ($LASTEXITCODE -ne 0) { throw "启动器编译失败（$arch）" }
    } finally { Pop-Location }
}

function Populate([string]$dir, [string]$arch) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Build-Full $arch (Join-Path $dir 'runtime\python')
    $tmpExe = Join-Path $WorkDir "launcher-$arch.exe"
    Build-Launcher $arch $tmpExe
    Copy-Item -LiteralPath $tmpExe -Destination (Join-Path $dir '音乐解密工具.exe') -Force
    foreach ($f in 'music_unlock.py', 'music_unlock_gui.py', 'README.md', '使用说明.txt', '启动音乐解密工具.bat') {
        Copy-Item -LiteralPath (Join-Path $here $f) -Destination (Join-Path $dir $f) -Force
    }
    $s = Get-ChildItem -LiteralPath $dir -Recurse -File -Force | Measure-Object Length -Sum
    '{0,-60} {1,4} 文件 {2,7:N2} MB' -f $dir, $s.Count, ($s.Sum / 1MB)
}

Populate (Join-Path $OutputRoot '音乐解密工具') 'amd64'
Populate (Join-Path $OutputRoot '音乐解密工具_32位') 'win32'
Write-Output '独立版目录生成完成'