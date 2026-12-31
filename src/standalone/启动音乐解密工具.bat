@echo off
rem 备用启动脚本：当「音乐解密工具.exe」被 SmartScreen / 杀毒软件拦截时改双击本文件
setlocal
cd /d "%~dp0"
if exist "%~dp0音乐解密工具.exe" (
    start "" "%~dp0音乐解密工具.exe" %*
    exit /b 0
)
if exist "%~dp0runtime\python\pythonw.exe" (
    start "" "%~dp0runtime\python\pythonw.exe" -E -s "%~dp0music_unlock_gui.py" %*
    exit /b 0
)
echo 未找到内置运行时（runtime\python\pythonw.exe），请先把压缩包完整解压后再运行。
pause
exit /b 1