@echo off
setlocal
set ROOT_DIR=%~dp0..

echo [DeployOps] Starting ASP.NET Core backend on http://127.0.0.1:5080 ...
start "DeployOps Server" cmd /k "cd /d "%ROOT_DIR%" && dotnet run --project src\DeployOps.Server\DeployOps.Server.csproj"

echo [DeployOps] Starting Vite frontend dev server on http://127.0.0.1:5173 ...
start "DeployOps Web" cmd /k "cd /d "%ROOT_DIR%\src\DeployOps.Web" && npm.cmd run dev"

echo [DeployOps] Open http://127.0.0.1:5173 in your browser.
endlocal
