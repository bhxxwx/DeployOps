@echo off
setlocal enabledelayedexpansion
set ROOT_DIR=%~dp0..
set WEB_DIR=%ROOT_DIR%\src\DeployOps.Web
set WWWROOT_DIR=%ROOT_DIR%\src\DeployOps.Server\wwwroot
set PUBLISH_DIR=%ROOT_DIR%\dist\DeployOps

echo [1/5] Building React frontend (tsc + vite)...
pushd "%WEB_DIR%"
call npm.cmd run build
if errorlevel 1 (
    popd
    echo [ERROR] Frontend build failed.
    exit /b 1
)
popd

echo [2/5] Syncing dist to DeployOps.Server/wwwroot...
if exist "%WWWROOT_DIR%" rmdir /s /q "%WWWROOT_DIR%"
mkdir "%WWWROOT_DIR%"
xcopy /E /I /Y /Q "%WEB_DIR%\dist\*" "%WWWROOT_DIR%\" >nul
if errorlevel 1 (
    echo [ERROR] Failed to copy frontend build artifacts to wwwroot.
    exit /b 1
)

echo [3/5] Running dotnet test (Release)...
pushd "%ROOT_DIR%"
dotnet test DeployOps.sln -c Release
if errorlevel 1 (
    popd
    echo [ERROR] Tests failed.
    exit /b 1
)

echo [4/5] Publishing WPF + WebView2 desktop shell (DeployOps.exe)...
if exist "%PUBLISH_DIR%" rmdir /s /q "%PUBLISH_DIR%"
dotnet publish src\DeployOps.Desktop\DeployOps.Desktop.csproj -c Release -o "%PUBLISH_DIR%" -p:SkipFrontendBuild=true
if errorlevel 1 (
    popd
    echo [ERROR] dotnet publish failed.
    exit /b 1
)

echo [5/5] Ensuring wwwroot static SPA assets in dist\DeployOps\wwwroot...
if not exist "%PUBLISH_DIR%\wwwroot" mkdir "%PUBLISH_DIR%\wwwroot"
xcopy /E /I /Y /Q "%WEB_DIR%\dist\*" "%PUBLISH_DIR%\wwwroot\" >nul
if errorlevel 1 (
    popd
    echo [ERROR] Failed to sync wwwroot to publish output.
    exit /b 1
)
popd

echo [SUCCESS] Package complete! Run: "%PUBLISH_DIR%\DeployOps.exe"
endlocal
