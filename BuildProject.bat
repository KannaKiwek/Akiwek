@echo off
setlocal EnableExtensions

rem Run a temporary copy so git updates can safely modify this script on disk.
if defined BUILDPROJECT_RUNNING goto :BuildRunner

set "BUILDPROJECT_ROOT=%~dp0"
if "%~1"=="" set "BUILDPROJECT_PAUSE=1"
set "BUILDPROJECT_RUNNING=1"
set "BUILDPROJECT_TEMP=%TEMP%\BuildProject-%RANDOM%-%RANDOM%.bat"

copy /Y "%~f0" "%BUILDPROJECT_TEMP%" >nul
if errorlevel 1 (
    echo Failed to create a temporary copy of the build script.
    pause
    exit /b 1
)

call "%BUILDPROJECT_TEMP%"
set "BUILDPROJECT_EXIT=%ERRORLEVEL%"
del "%BUILDPROJECT_TEMP%" >nul 2>&1
exit /b %BUILDPROJECT_EXIT%

:BuildRunner
pushd "%BUILDPROJECT_ROOT%" || goto :Failure

echo Checking repository state...
for /f "delims=" %%B in ('git branch --show-current 2^>nul') do set "BUILDPROJECT_BRANCH=%%B"

git status --porcelain >nul 2>&1
if errorlevel 1 (
    echo Git status failed. Make sure this is a valid Git repository.
    goto :Failure
)

echo Building current checkout "%BUILDPROJECT_BRANCH%"...

echo Closing any running instances...
for %%P in (KannaKiwek.exe KannaKiwek.Manager.exe) do taskkill /IM "%%P" /F >nul 2>&1

if not exist "Build" (
    echo Preparing Build folder...
    mkdir "Build"
    if errorlevel 1 goto :Failure
)

echo AS3 compilation is handled once by package-build.ps1.

echo Restoring solution once for faster project builds...
dotnet restore "KannaKiwek.sln"
if errorlevel 1 goto :Failure

call :BuildProject "KannaKiwek.App.Avalonia\KannaKiwek.App.Avalonia.csproj" "App" || goto :Failure
call :BuildProject "KannaKiwek.Manager.Avalonia\KannaKiwek.Manager.Avalonia.csproj" "Manager" || goto :Failure
call :BuildProject "KannaKiwek.Plugin.DailyTracker\KannaKiwek.Plugin.DailyTracker.csproj" "DailyTracker Plugin" || goto :Failure
call :BuildProject "KannaKiwek.Plugin.ButlerV5\KannaKiwek.Plugin.ButlerV5.csproj" "ButlerV5 Plugin" || goto :Failure
call :BuildProject "KannaKiwek.Plugin.Cosmetics\KannaKiwek.Plugin.Cosmetics.csproj" "Cosmetics Plugin" || goto :Failure
call :BuildProject "KannaKiwek.Plugin.EventTracker\KannaKiwek.Plugin.EventTracker.csproj" "EventTracker Plugin" || goto :Failure
call :BuildProject "KannaKiwek.Plugin.ArmyHub\KannaKiwek.Plugin.ArmyHub.csproj" "ArmyHub Plugin" || goto :Failure
call :BuildProject "KannaKiwek.Plugin.Omniscope\KannaKiwek.Plugin.Omniscope.csproj" "OMNISCOPE Plugin" || goto :Failure
echo Verifying OMNISCOPE staging...
if not exist "Build\plugins\KannaKiwek.Plugin.Omniscope.dll" (
    echo OMNISCOPE built without staging its plugin DLL. Check the plugin build output above.
    goto :Failure
)

echo Compiling AS3 once, then packaging and organizing output...
powershell -NoProfile -ExecutionPolicy Bypass -File "BuildTools\package-build.ps1"
if errorlevel 1 goto :Failure
if not exist "Build\KannaKiwek.exe" (
    echo Build completed without producing KannaKiwek.exe in Build folder.
    goto :Failure
)

echo.
echo ==========================================================
echo Fast Build complete! The application is located in the Build folder.
echo You can run KannaKiwek.Manager.exe or KannaKiwek.exe from there.
echo ==========================================================
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; $exe=Join-Path $env:BUILDPROJECT_ROOT 'Build\KannaKiwek.exe'; $process=Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru; Start-Sleep -Milliseconds 500; if ($process.HasExited) { exit 1 }"
if errorlevel 1 (
    echo KannaKiwek could not be started. Launch Build\KannaKiwek.exe manually to inspect startup errors.
    goto :Failure
)
set "BUILD_EXIT_CODE=0"
goto :Finish

:BuildProject
echo Building %~2 (Fast Dev Build)...
dotnet build "%~1" -c Release --no-restore
if errorlevel 1 exit /b 1
exit /b 0

:Failure
set "BUILD_EXIT_CODE=1"
echo.
echo Fast Build failed. Check the output above for details.

:Finish
if defined BUILDPROJECT_PAUSE pause
popd
exit /b %BUILD_EXIT_CODE%
