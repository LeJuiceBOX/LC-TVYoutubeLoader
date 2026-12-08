@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
    echo Install the .NET SDK first: https://dotnet.microsoft.com/download
    pause
    exit /b 1
)
dotnet build -c Release
if errorlevel 1 (
    echo.
    echo The build failed. The errors are above.
    pause
    exit /b 1
)
echo.
echo Done. Import this in r2modman or upload it to Thunderstore: %~dp0dist\Phrawgs_TV_YouTube_Loader.zip
pause
