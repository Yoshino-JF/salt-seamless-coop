@echo off
set /p SLOT=请输入要进入的存档槽（从 0 开始）:
"%~dp0SaltCoop.exe" --profile dev-guest --autoload %SLOT%
if errorlevel 1 pause
