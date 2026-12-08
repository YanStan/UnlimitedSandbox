@echo off
setlocal DisableDelayedExpansion
title Unlimited Troglodyte patch installer
echo.
echo Unlimited - Troglodyte patch
echo No PowerShell, no folder-picker, no internet.
echo.
set "SRC=%~dp0"
if not exist "%SRC%Assets\Scripts\Mobs\TestMonsterSpawner.cs" goto badsource
set "ROOT=%~1"
if defined ROOT goto normalize
if exist "%SRC%ProjectSettings\ProjectVersion.txt" (
    set "ROOT=%SRC%"
    goto normalize
)
echo Paste or drag the actual Unity PROJECT folder here.
echo The project folder contains Assets and ProjectSettings.
echo.
set /p "ROOT=Project path: "
if not defined ROOT goto badroot
:normalize
set "ROOT=%ROOT:"=%"
for %%I in ("%ROOT%") do set "ROOT=%%~fI"
if exist "%ROOT%\ProjectSettings\ProjectVersion.txt" goto validate
if exist "%ROOT%\..\ProjectSettings\ProjectVersion.txt" (
    for %%I in ("%ROOT%\..") do set "ROOT=%%~fI"
)
:validate
if not exist "%ROOT%\ProjectSettings\ProjectVersion.txt" goto badroot
if not exist "%ROOT%\Assets\Scripts\Mobs\TestMonsterSpawner.cs" goto badroot
for %%I in ("%SRC%.") do set "SRCFULL=%%~fI"
echo.
echo Project: "%ROOT%"
if /i "%ROOT%"=="%SRCFULL%" goto verifiedmanual
set "BACKUP=%LOCALAPPDATA%\UnlimitedPatchBackups\Troglodyte-%RANDOM%-%RANDOM%"
echo Close Unity before applying the patch.
echo.
pause
echo.
echo Installing files...
call :InstallFile "Assets\Resources\Unlimited\TroglodyteNative.glb" || goto failed
call :InstallFile "Assets\Resources\Unlimited\TroglodyteNative.glb.meta" || goto failed
call :InstallFile "Assets\Resources\Unlimited\TroglodyteNativeMotion.bytes" || goto failed
call :InstallFile "Assets\Resources\Unlimited\TroglodyteNativeMotion.bytes.meta" || goto failed
call :InstallFile "Assets\Scripts\Mobs\TroglodyteResource.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\TroglodyteResource.cs.meta" || goto failed
call :InstallFile "Assets\Resources\Unlimited\TroglodyteSurfaceRefs.asset" || goto failed
call :InstallFile "Assets\Resources\Unlimited\TroglodyteSurfaceRefs.asset.meta" || goto failed
call :InstallFile "Assets\Scripts\Mobs\MobCatalog.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\Editor\MobCatalogEditor.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\TestMonsterSpawner.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\TestMonster.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\Editor\UnlimitedAssetLayout.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\InspectionGroundAnchor.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\Editor\TroglodytePatchCheck.cs" || goto failed
call :InstallFile "Assets\Scripts\Mobs\Editor\TroglodytePatchCheck.cs.meta" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\Body_Albedo64.png" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\Body_Albedo64.png.meta" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\Eye_Albedo64.png" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\Eye_Albedo64.png.meta" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\Troglodyte.mat" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\Troglodyte.mat.meta" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\TroglodyteUpperJaw.mat" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\TroglodyteUpperJaw.mat.meta" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\TroglodyteMutantHide.shader" || goto failed
call :InstallFile "Assets\Materials\Monsters\Troglodyte\TroglodyteMutantHide.shader.meta" || goto failed
echo.
echo SUCCESS: Every installed file matches the patch.
echo Backup of overwritten files: "%BACKUP%"
goto finish
:verifiedmanual
echo SUCCESS: Patch is already extracted into the project root.
echo Checking current spawner and model...
:finish
findstr /L /C:"TroglodyteResource.LoadEntry()" "%ROOT%\Assets\Scripts\Mobs\TestMonsterSpawner.cs" >nul
if errorlevel 1 goto failed
if not exist "%ROOT%\Assets\Resources\Unlimited\TroglodyteNative.glb" goto failed
echo Model: "%ROOT%\Assets\Resources\Unlimited\TroglodyteNative.glb"
echo Ready. Open Unity, clear Console and wait for imports.
pause
exit /b 0
:InstallFile
set "REL=%~1"
set "FROM=%SRC%%REL%"
set "TO=%ROOT%\%REL%"
if not exist "%FROM%" (
    echo Missing patch file: "%FROM%"
    exit /b 1
)
if exist "%TO%" (
    fc /b "%FROM%" "%TO%" >nul
    if not errorlevel 1 exit /b 0
    for %%I in ("%BACKUP%\%REL%") do if not exist "%%~dpI" mkdir "%%~dpI"
    copy /b /y "%TO%" "%BACKUP%\%REL%" >nul
    if errorlevel 1 exit /b 1
)
for %%I in ("%TO%") do if not exist "%%~dpI" mkdir "%%~dpI"
copy /b /y "%FROM%" "%TO%" >nul
if errorlevel 1 exit /b 1
fc /b "%FROM%" "%TO%" >nul
if errorlevel 1 exit /b 1
echo OK %REL%
exit /b 0
:badsource
echo ERROR: First extract the entire ZIP into a folder.
pause
exit /b 1
:badroot
echo ERROR: The selected folder is not the Unlimited Unity project.
echo Choose the folder containing Assets and ProjectSettings.
pause
exit /b 1
:failed
echo ERROR: Installation or verification failed.
pause
exit /b 1
