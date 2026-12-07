@echo off
chcp 65001 >nul
echo SpireReplay をビルドします...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Pack.ps1" %*
if errorlevel 1 (echo.& echo ★ ビルド失敗。上のエラーを送ってください。) else (echo.& echo ★ 成功。pack\mods の中に SpireReplay ができました。)
pause
