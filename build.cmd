@echo off
setlocal
cd /d "%~dp0"
echo === MauveBar 0.2.0 - build locale Windows x64 ===
where dotnet >nul 2>nul
if errorlevel 1 goto missing
dotnet --version
if errorlevel 1 goto missing
echo.
echo [1/2] Test di sorgente, FFT, layout e progressione...
dotnet run --project "tests\MauveBar.CoreTests\MauveBar.CoreTests.csproj" -c Release
if errorlevel 1 goto failed
echo.
echo [2/2] Compilazione e pubblicazione...
dotnet publish "src\MauveBar\MauveBar.csproj" -c Release -r win-x64 --self-contained true -o "build\MauveBar"
if errorlevel 1 goto failed
if not exist "build\MauveBar\MauveBar.exe" goto failed
echo.
echo BUILD COMPLETATA. Eseguibile:
echo "%~dp0build\MauveBar\MauveBar.exe"
echo Avvia l'eseguibile manualmente. Non spostarlo da solo: servono i file accanto.
pause
exit /b 0
:missing
echo.
echo Serve il .NET 10 SDK x64. Scaricalo dal sito ufficiale Microsoft:
echo https://dotnet.microsoft.com/download/dotnet/10.0
pause
exit /b 1
:failed
echo.
echo Compilazione o test non riusciti. Copia qui l'output completo della finestra.
pause
exit /b 1
