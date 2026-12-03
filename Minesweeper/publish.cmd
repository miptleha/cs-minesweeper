@echo off
setlocal
cd /d "%~dp0"

echo [1/3] Publishing solution (all projects except Uno)...
dotnet publish -c Release
if errorlevel 1 exit /b 1

echo [2/3] Publishing Uno separately...
dotnet publish src\minesweeperuno -c Release -p:Uno=true
if errorlevel 1 exit /b 1

echo [3/3] Zipping dist folders...
:: ---- Get version from Directory.Build.props ----
set "VERSION="
for /f "tokens=2 delims=<> " %%A in ('findstr /i /c:"<Version>" "Directory.Build.props"') do (
    set "VERSION=%%A"
    goto :gotver
)
:gotver
if not defined VERSION (
    echo Error: can't read version from Directory.Build.props file
    exit /b 1
)

:: ---- Pack all folders inside dist ----
set "RID=win-x64"
for /d /r "%~dp0" %%D in (dist) do (
    del /q "%%D\*.zip" 2>nul
    for /d %%S in ("%%D\*") do (
        echo   %%~nxS-v%VERSION%-%RID%.zip
        tar -a -c -f "%%D\%%~nxS-v%VERSION%-%RID%.zip" -C "%%D" "%%~nxS"
    )
)

echo Done. See dist folders.
endlocal
