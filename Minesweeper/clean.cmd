@echo off
setlocal enabledelayedexpansion

set "BASE_PATH=%~dp0"
echo Remove bin, obj, dist â "%BASE_PATH%"...

for %%F in (bin obj dist) do (
    for /d /r "%BASE_PATH%" %%I in (%%F) do (
        if exist "%%I" (
            echo Remove: %%I
            rmdir /s /q "%%I"
        )
    )
)

echo Done.
endlocal
