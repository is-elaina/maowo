param(
    [string]$Installer = 'D:\jieasuo\008\猫窝_安装_v1.0.exe',
    [string]$Target = (Join-Path $env:TEMP ('CatNestInstallE2E_' + [guid]::NewGuid().ToString('N')))
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Get-TopWindows([int]$ProcessId) {
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $condition)
}

function Invoke-Button {
    param([int]$ProcessId, [string[]]$Names)
    foreach ($window in (Get-TopWindows $ProcessId)) {
        $condition = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Button)
        $buttons = $window.FindAll([System.Windows.Automation.TreeScope]::Subtree, $condition)
        foreach ($button in $buttons) {
            $actual = $button.Current.Name
            foreach ($name in $Names) {
                $match = ($actual -eq $name) -or
                    ($name.EndsWith('*') -and $actual.StartsWith($name.TrimEnd('*')))
                if ($match) {
                    $pattern = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
                    $pattern.Invoke()
                    return $actual
                }
            }
        }
    }
    return $null
}

$process = $null
try {
    $process = Start-Process -FilePath $Installer -PassThru
    Start-Sleep -Seconds 2
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $editCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $edit = $root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $editCondition)
    if ($null -eq $edit) { throw '找不到安装路径输入框' }
    $value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $value.SetValue($Target)

    $checkCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::CheckBox)
    foreach ($check in $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, $checkCondition)) {
        $toggle = $check.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) {
            $toggle.Toggle()
        }
    }

    if (-not (Invoke-Button $process.Id @('立即安装'))) { throw '找不到安装按钮' }
    $done = $false
    for ($i = 0; $i -lt 140 -and -not $done; $i++) {
        Start-Sleep -Milliseconds 500
        if (Invoke-Button $process.Id @('否*', 'No*')) {
            $done = $true
            break
        }
        if (Invoke-Button $process.Id @('确定', 'OK')) {
            throw '安装器返回失败对话框'
        }
    }
    if (-not $done) { throw '安装完成对话框等待超时' }
    Start-Sleep -Seconds 1

    foreach ($file in @('猫窝.exe', 'uninstall.exe', 'tools\geek\geek.exe', 'tools\7z\7zFM.exe', 'tools\7z\7z.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Target $file))) {
            throw "安装后缺少 $file"
        }
    }
    Write-Output '安装文件复制: OK'

    $uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\猫窝'
    $menuKey = 'HKCU:\Software\Classes\*\shell\CatNest.7Zip'
    if (-not (Test-Path $uninstallKey)) { throw '卸载登记未创建' }
    if (-not (Test-Path $menuKey)) { throw '7-Zip 右键菜单未创建' }
    Write-Output '卸载登记与右键菜单创建: OK'

    $uninstall = Start-Process -FilePath (Join-Path $Target 'uninstall.exe') -ArgumentList '--uninstall' -PassThru
    Start-Sleep -Seconds 2
    if (-not (Invoke-Button $uninstall.Id @('狠心卸载'))) { throw '找不到卸载确认按钮' }
    for ($i = 0; $i -lt 250 -and (Test-Path -LiteralPath $Target); $i++) {
        Start-Sleep -Milliseconds 200
    }
    if (Test-Path -LiteralPath $Target) { throw '卸载后程序目录仍存在' }
    if (Test-Path $uninstallKey) { throw '卸载登记仍存在' }
    if (Test-Path $menuKey) { throw '右键菜单仍存在' }
    Write-Output '完整安装→卸载→目录/登记/菜单清理: OK'
}
finally {
    if ($process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $Target) {
        Write-Output "临时目录仍存在：$Target"
    }
}
