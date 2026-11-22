@echo off
setlocal
set ROOT_DIR=%~dp0..

echo [DeployOps] Starting Vite frontend dev server on http://127.0.0.1:5173 ...
start "DeployOps Web" cmd /k "cd /d "%ROOT_DIR%\src\DeployOps.Web" && npm.cmd run dev"

echo [DeployOps] Starting WPF WebView2 desktop shell (--dev)...
start "DeployOps Desktop" cmd /k "cd /d "%ROOT_DIR%" && dotnet run --project src\DeployOps.Desktop\DeployOps.Desktop.csproj -- --dev"

endlocal
