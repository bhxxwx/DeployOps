# AGENTS.md — DeployOps AI Engineering Guide

> **Cross-References**: [README.md](./README.md) · [实施计划.md](./实施计划.md) · [English](#english) · [简体中文](#简体中文)

---

<a id="english"></a>

## English Overview

[Switch to 简体中文](#简体中文)

### 1. Project Identity & Core Goal
**DeployOps** (`远程项目发布与管理`) is a local Windows-hosted deployment and remote Linux operations workbench targeting Ubuntu servers over SSH/SFTP. It ships as a **WPF + Edge WebView2 desktop shell** (`DeployOps.exe`) that embeds and manages the **ASP.NET Core (`DeployOps.Server`)** backend on a loopback port alongside a **React + TypeScript SPA (`DeployOps.Web`)**. Core capabilities cover encrypted SSH host management, real-time SHA-256 + `Tar.Gz` incremental sync, optional local `dotnet publish` + deployment pipelines, remote project file management, `systemd` & `tmux` migration/governance, Nginx config management, and Certbot TLS lifecycle management.

### 2. Tech Stack & Runtime Constraints
- **SDK & Solutions**: `global.json` pins `.NET SDK 11.0.100` (`rollForward: latestFeature`); solution `DeployOps.sln`.
- **Server (`DeployOps.Server`)**: `net10.0`, `Microsoft.NET.Sdk.Web`, `StaticWebAssetsEnabled=false` (`wwwroot\**` excluded from default items and produced by `src/FrontendPublish.targets`). Key packages: `SSH.NET 2026.0.1`, `Microsoft.EntityFrameworkCore.Sqlite 10.*`, `DotNet.Glob 3.1.3`, `Serilog.AspNetCore 11.0.0`, `Serilog.Sinks.Console 6.1.1`, `Serilog.Sinks.File 7.0.0`, `Microsoft.AspNetCore.OpenApi 10.0.15`.
- **Desktop (`DeployOps.Desktop`)**: `net10.0-windows`, `WinExe` (`AssemblyName=DeployOps`), WPF + `Microsoft.Web.WebView2 1.0.4314.35`, hosts `DeployOps.Server` in-process.
- **Frontend (`DeployOps.Web`)**: `React 19.2`, `TypeScript 5.9` (`strict: true`, `noUnusedLocals`, `noUnusedParameters`), `Vite 7.3`, `Tailwind CSS 4.1`, `@tanstack/react-query 5.90`, `Zustand 5.0`, `react-router-dom 7.13`, `@microsoft/signalr 10.0`, `@monaco-editor/react 4.7`, `lucide-react 0.562`.
- **Tests (`DeployOps.Tests`)**: `net10.0`, `xUnit 2.9.3`, `Microsoft.AspNetCore.Mvc.Testing 10.*`; `InternalsVisibleTo("DeployOps.Tests")` enabled in `DeployOps.Server`.
- **Windows PowerShell Constraint**: If execution policy blocks `npm.ps1`, always invoke `npm.cmd` (or the `.cmd` scripts under `scripts/`).
- **Target Remote OS**: Ubuntu Linux (`docker/test-ubuntu/Dockerfile` provides an Ubuntu 24.04 container with `openssh-server`, `python3`, `tmux`, `curl`, `sudo`; test accounts `root`/`rootpass`, `deploy`/`deploypass`).

### 3. Repository Map

| Path | Responsibility |
| :--- | :--- |
| `DeployOps.sln`, `global.json`, `DeployOps.iss` | Solution definition, .NET SDK pin (`11.0.100`), Inno Setup installer script |
| `src/FrontendPublish.targets` | MSBuild targets integrating `DeployOps.Web` build output into server/desktop publish |
| `scripts/dev.cmd`, `scripts/dev-desktop.cmd`, `scripts/package.cmd` | Browser dev mode, WPF+Vite HMR dev mode, and desktop release packaging (`dist\DeployOps\`) |
| `docker/test-ubuntu/Dockerfile` | Optional Ubuntu 24.04 SSH test target container (`2222:22`, `15000:5000`) |
| `src/DeployOps.Desktop/` | WPF + WebView2 desktop wrapper (`App.xaml.cs`, `MainWindow.xaml.cs`, `NativeWindowHelper.cs`) |
| `src/DeployOps.Server/Program.cs`, `Hosting/DeployOpsServerHost.cs` | Server entrypoint (`public partial class Program`) and ASP.NET Core host builder |
| `src/DeployOps.Server/Controllers/` | REST API controllers: `Hosts`, `Projects`, `Deployments`, `ProjectFiles`, `FileSystem`, `Systemd`, `Tmux`, `Nginx`, `Certbot`, `AppLogs` |
| `src/DeployOps.Server/Data/` | `DeployOpsDbContext` (EF Core SQLite) & entities (`HostEntity`, `ProjectEntity`, `DeploymentRunEntity`, `DeploymentFileChangeEntity`, `AppSettingEntity`) |
| `src/DeployOps.Server/Models/` | Backend request/response DTO records aligned with frontend `types.ts` |
| `src/DeployOps.Server/Security/` | `DeployOpsException`, `PosixShellEscaper` (POSIX quoting & path/unit/domain validators), DPAPI credential protection |
| `src/DeployOps.Server/Hubs/DeployLogHub.cs` | SignalR Hub (`/hubs/deploy`) streaming deployment logs, progress, and `journalctl` output |
| `src/DeployOps.Server/Logging/` | `SerilogSetup.cs` & `AppLogStream.cs` (`%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`, 5-day retention) |
| `src/DeployOps.Server/Services/Ssh/` | `SshSessionFactory.cs`, `RemoteCommandExecutor.cs` (`sudo -S` + secret scrubbing), `HostProbeService.cs` |
| `src/DeployOps.Server/Services/Sync/` | `RealTimeHashTarSyncEngine.cs` (`ISyncEngine`), `LocalFileScanner.cs`, `RemoteFileScanner.cs`, `SyncDiffCalculator.cs`, `ExcludeRuleMatcher.cs`, `TarGzPacker.cs` |
| `src/DeployOps.Server/Services/Pipeline/` | `DeploymentPipelineService.cs`, `LocalBuildRunner.cs`, `HealthCheckService.cs`, `ProjectLockManager.cs` |
| `src/DeployOps.Server/Services/ProjectFiles/` | `ProjectFileManager.cs` (remote file browse/edit/upload/download inside project `RemoteWorkDir`) |
| `src/DeployOps.Server/Services/Systemd/` | `SystemdServiceManager.cs`, `ServiceUnitParser.cs`, `ProtectedServicesGuard.cs` |
| `src/DeployOps.Server/Services/Tmux/` | `TmuxMigrationService.cs`, `TmuxProcessTreeParser.cs` (`#{pane_pid}` tree extraction) |
| `src/DeployOps.Server/Services/Nginx/`, `Certbot/` | `NginxServiceManager.cs` and `CertbotServiceManager.cs` |
| `src/DeployOps.Web/src/api/` | `client.ts` (fetch wrapper), `signalr.ts` (`/hubs/deploy` client), `types.ts` (DTO contracts) |
| `src/DeployOps.Web/src/stores/appStore.ts` | Zustand global UI state (drawers, theme, active streams) |
| `src/DeployOps.Web/src/pages/` | 8 routed pages: `DashboardPage`, `HostsPage`, `ProjectsPage`, `ProjectDetailPage`, `ProjectFilesPage`, `ServicesPage`, `NginxPage`, `CertbotPage` |
| `src/DeployOps.Web/src/components/` | `AppLayout`, modals, Monaco editors (`NginxCodeEditor`, `ProjectCodeEditor`, `SystemdCodeEditor`), drawers (`DeployLogDrawer`, `JournalctlDrawer`, `ResizableRightDrawer`) |
| `tests/DeployOps.Tests/` | Unit & integration tests (`ApiIntegrationTests`, `SecurityTests`, `SyncEngineTests`, `SystemdAndTmuxTests`, `NginxTests`, `CertbotTests`, `HostAndProjectFilesTests`, `LoggingAndHostTests`) |

### 4. Architecture & Key Flows
- **Desktop / Browser Dual Hosting**: In production/desktop mode, `DeployOps.Desktop` (`App.xaml.cs` / `MainWindow.xaml.cs`) embeds `DeployOps.Server` on an ephemeral `127.0.0.1` port and navigates WebView2 to it, shutting the server down gracefully on exit. In dev mode, Vite runs on `127.0.0.1:5173` and proxies `/api` and `/hubs` (WebSocket) to `http://127.0.0.1:5080`.
- **Security Boundaries**:
  - Server binds strictly to `127.0.0.1` (no multi-user login).
  - SSH passwords, private keys, passphrases, and `sudo` passwords are encrypted with Windows DPAPI (`IDataProtectionProvider`, `%LocalAppData%\DeployOps\dpapi-keys`). `HostDto` only exposes boolean flags (`hasPassword`, etc.)—never plaintext or ciphertext secrets.
  - SSH connections enforce TOFU host key fingerprint validation (`HostEntity.HostKeyFingerprint`, updated via `POST /api/hosts/{id}/trust-fingerprint`).
  - All remote shell arguments, paths, unit names, nginx paths, domains, and cert names must pass `PosixShellEscaper` validators/single-quote escaping.
- **Incremental Sync & Pipeline Flow**:
  1. `DeploymentsController.PreviewDiff` calls `ISyncEngine.ComputeDiffAsync` (local parallel SHA-256 + ELF executable detection vs. remote `python3`/`sha256sum` scan filtered by `ExcludeRuleMatcher`).
  2. `DeploymentsController.StartDeploy` queues `DeploymentPipelineService`: acquires per-project lock (`ProjectLockManager`), runs optional local `dotnet publish` (`LocalBuildRunner`), remote Pre-Deploy hook, optional service stop & `.tar.gz` backup, `TarGzPacker` single-archive SFTP upload & remote extract, optional protected extra-file cleanup, `chmod +x`, service start/restart, remote Post-Deploy hook, and `HealthCheckService` (`systemctl is-active` + optional HTTP check). Live output streams over `DeployLogHub` (`/hubs/deploy`).

### 5. Coding Conventions & Design Patterns
- **Backend Conventions**: Primary constructors on controllers/services; `sealed` classes where inheritance is not intended; domain errors throw `DeployOpsException(code, message, statusCode)` returning JSON `{ code, message }`.
- **DTO Contract Alignment**: Backend C# `record` types in `src/DeployOps.Server/Models/*.cs` map 1:1 to TypeScript interfaces in `src/DeployOps.Web/src/api/types.ts` (camelCase JSON serialization).
- **Frontend Conventions**: React Query (`@tanstack/react-query`) for server state (`staleTime: 10_000`, `refetchOnWindowFocus: false`); Zustand (`appStore.ts`) for global drawer/UI state; Tailwind CSS v4 (`@tailwindcss/vite`) with `monacoTheme.ts` and `logHighlight.ts` for terminal/editor consistency. Strict TypeScript (`noUnusedLocals`, `noUnusedParameters`) is enforced on `npm.cmd run build`.
- **Line Endings & Logs**: Remote Linux config files generated by Nginx/Systemd templates must emit LF (`\n`) without `\r`. App-level logs use Serilog (`SerilogSetup`) and expose recent buffer/files via `AppLogsController`.

### 6. Build, Test & Publish Commands
> **Note**: Run commands from the repository root on Windows. Use `npm.cmd` instead of `npm` inside PowerShell.

- **Dev (Browser + Hot Reload)**: `scripts\dev.cmd` (starts `DeployOps.Server` on `:5080` and Vite on `:5173`).
- **Dev (Desktop WPF + Vite HMR)**: `scripts\dev-desktop.cmd`.
- **Frontend Type-Check & Build**:
  ```cmd
  cd src\DeployOps.Web && npm.cmd run build
  ```
- **Backend & Integration Tests**:
  ```cmd
  dotnet test DeployOps.sln
  ```
- **Package Desktop Release (`dist\DeployOps\DeployOps.exe`)**:
  ```cmd
  scripts\package.cmd
  ```
- **Optional Ubuntu SSH Test Container**:
  ```cmd
  docker build -t deployops-test-ubuntu docker/test-ubuntu
  docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
  ```

### 7. Guardrails & Modification Checklist
1. **Never Bypass `PosixShellEscaper`**: Any new remote path, unit name, nginx relative path, log filename, backup ID, domain, or cert name must be validated and single-quote escaped via `PosixShellEscaper`. Add corresponding cases to `SecurityTests.cs` / `NginxTests.cs` / `CertbotTests.cs`.
2. **Never Leak Credentials**: Never return encrypted or decrypted SSH/sudo secrets in DTOs or logs; ensure `sudo -S` inputs are scrubbed before SignalR streaming, Serilog output, or SQLite persistence.
3. **Preserve Dual Defense & Service Exclusivity**: Keep `ExcludeRuleMatcher` applied to both upload diffing and remote cleanup. Keep single-project-per-systemd-unit binding checks intact in `ProjectsController` (`SERVICE_ALREADY_BOUND`, HTTP 409).
4. **Sync Layer Contracts Across Stack**:
   - Updating a backend DTO in `src/DeployOps.Server/Models/*.cs` or controller route → update `src/DeployOps.Web/src/api/types.ts` and `client.ts`.
   - Updating SignalR hub events in `DeployLogHub.cs` → update `src/DeployOps.Web/src/api/signalr.ts` and `DeployLogDrawer.tsx` / `JournalctlDrawer.tsx`.
   - Adding a page route → register in `src/DeployOps.Web/src/App.tsx` and navigation in `AppLayout.tsx`.
   - Modifying `DeployOps.Server` startup or logging → verify both `DeployOps.Server/Program.cs` and `DeployOps.Desktop/App.xaml.cs` / `MainWindow.xaml.cs`, plus `ApiIntegrationTests.cs` (which uses `WebApplicationFactory<Program>`).

---

<a id="简体中文"></a>

## 简体中文指南

[Switch to English](#english)

### 1. 项目定位与核心目标
**DeployOps（远程项目发布与管理）** 是一个面向本地 Windows 开发环境到远端 Ubuntu Linux 服务器的轻量级自托管部署与运维工作台。项目以 **WPF + Edge WebView2 原生桌面壳（`DeployOps.exe`）** 形态运行，进程内嵌托管 **ASP.NET Core 后端（`DeployOps.Server`）** 并渲染 **React + TypeScript SPA 前端（`DeployOps.Web`）**。核心能力涵盖：DPAPI 加密的 SSH 资产与指纹管理、纯 `.NET` 实时 SHA-256 + `Tar.Gz` 增量同步、可选本地 `dotnet publish` 流水线、远端项目文件在线管理、`systemd` 与 `tmux` 迁移治理、Nginx 配置管理及 Certbot SSL 证书管理。

### 2. 技术栈与运行时约束
- **SDK 与解决方案**：根目录 `global.json` 锁定 `.NET SDK 11.0.100`（`rollForward: latestFeature`），解决方案为 `DeployOps.sln`。
- **后端（`DeployOps.Server`）**：目标框架 `net10.0`（`Microsoft.NET.Sdk.Web`），禁用 `StaticWebAssetsEnabled` 且 `DefaultItemExcludes` 排除 `wwwroot\**`（由 `src/FrontendPublish.targets` 联动构建）。核心依赖：`SSH.NET 2026.0.1`、`Microsoft.EntityFrameworkCore.Sqlite 10.*`、`DotNet.Glob 3.1.3`、`Serilog.AspNetCore 11.0.0`、`Serilog.Sinks.Console 6.1.1`、`Serilog.Sinks.File 7.0.0`、`Microsoft.AspNetCore.OpenApi 10.0.15`。
- **桌面端（`DeployOps.Desktop`）**：`net10.0-windows`、`WinExe`（程序集名 `DeployOps`）、WPF + `Microsoft.Web.WebView2 1.0.4314.35`，引用 `DeployOps.Server` 与 `FrontendPublish.targets`。
- **前端（`DeployOps.Web`）**：`React 19.2`、`TypeScript 5.9`（开启 `strict`、`noUnusedLocals`、`noUnusedParameters`）、`Vite 7.3`、`Tailwind CSS 4.1`、`@tanstack/react-query 5.90`、`Zustand 5.0`、`react-router-dom 7.13`、`@microsoft/signalr 10.0`、`@monaco-editor/react 4.7`、`lucide-react 0.562`。
- **测试（`DeployOps.Tests`）**：`net10.0`、`xUnit 2.9.3`、`Microsoft.AspNetCore.Mvc.Testing 10.*`；服务端已配置 `InternalsVisibleTo("DeployOps.Tests")`。
- **Windows PowerShell 注意事项**：若系统策略拦截 `npm.ps1`，构建和脚本必须统一使用 `npm.cmd` 或 `scripts\*.cmd`。
- **远端目标环境**：Ubuntu Linux；`docker/test-ubuntu/Dockerfile` 提供预装 `openssh-server`、`python3`、`tmux`、`curl`、`sudo` 的 Ubuntu 24.04 测试镜像（`root/rootpass`、`deploy/deploypass`）。

### 3. 关键文件索引表（Repository Map）

| 路径 | 核心职责 |
| :--- | :--- |
| `DeployOps.sln`、`global.json`、`DeployOps.iss` | 解决方案定义、SDK 版本锁定（`11.0.100`）、Inno Setup 安装包脚本 |
| `src/FrontendPublish.targets` | MSBuild 构建目标，将 `DeployOps.Web` 编译产物集成到服务端/桌面端发布流程 |
| `scripts/dev.cmd`、`scripts/dev-desktop.cmd`、`scripts/package.cmd` | 纯浏览器开发联调、WPF+Vite 热更新联调、桌面端一键打包输出（`dist\DeployOps\`） |
| `docker/test-ubuntu/Dockerfile` | Ubuntu 24.04 SSH 测试容器定义（端口映射 `2222:22`、`15000:5000`） |
| `src/DeployOps.Desktop/` | WPF + WebView2 桌面外壳（`App.xaml.cs`、`MainWindow.xaml.cs`、`NativeWindowHelper.cs`） |
| `src/DeployOps.Server/Program.cs`、`Hosting/DeployOpsServerHost.cs` | 后端启动入口（暴露 `public partial class Program` 供集成测试）与主机构建器 |
| `src/DeployOps.Server/Controllers/` | REST 控制器：`Hosts`、`Projects`、`Deployments`、`ProjectFiles`、`FileSystem`、`Systemd`、`Tmux`、`Nginx`、`Certbot`、`AppLogs` |
| `src/DeployOps.Server/Data/` | `DeployOpsDbContext`（EF Core SQLite）与实体（`HostEntity`、`ProjectEntity`、`DeploymentRunEntity`、`DeploymentFileChangeEntity`、`AppSettingEntity`） |
| `src/DeployOps.Server/Models/` | 后端请求/响应 DTO `record`，与前端 `types.ts` 一一对应 |
| `src/DeployOps.Server/Security/` | `DeployOpsException`、`PosixShellEscaper`（POSIX 转义及路径/服务名/Nginx/域名校验）、DPAPI 凭据保护 |
| `src/DeployOps.Server/Hubs/DeployLogHub.cs` | SignalR Hub（`/hubs/deploy`），实时推送部署日志、传输进度及 `journalctl` 流 |
| `src/DeployOps.Server/Logging/` | `SerilogSetup.cs` 与 `AppLogStream.cs`（滚动日志位于 `%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`，保留 5 天） |
| `src/DeployOps.Server/Services/Ssh/` | `SshSessionFactory.cs`、`RemoteCommandExecutor.cs`（`sudo -S` 与敏感词脱敏）、`HostProbeService.cs` |
| `src/DeployOps.Server/Services/Sync/` | `RealTimeHashTarSyncEngine.cs`（`ISyncEngine`）、`LocalFileScanner.cs`、`RemoteFileScanner.cs`、`SyncDiffCalculator.cs`、`ExcludeRuleMatcher.cs`、`TarGzPacker.cs` |
| `src/DeployOps.Server/Services/Pipeline/` | `DeploymentPipelineService.cs`、`LocalBuildRunner.cs`、`HealthCheckService.cs`、`ProjectLockManager.cs` |
| `src/DeployOps.Server/Services/ProjectFiles/` | `ProjectFileManager.cs`（受限于项目 `RemoteWorkDir` 的远端文件浏览/读写/上传下载） |
| `src/DeployOps.Server/Services/Systemd/` | `SystemdServiceManager.cs`、`ServiceUnitParser.cs`、`ProtectedServicesGuard.cs` |
| `src/DeployOps.Server/Services/Tmux/` | `TmuxMigrationService.cs`、`TmuxProcessTreeParser.cs`（沿 `#{pane_pid}` 子进程树解析真实应用） |
| `src/DeployOps.Server/Services/Nginx/`、`Certbot/` | `NginxServiceManager.cs`（配置/备份/语法校验/日志）与 `CertbotServiceManager.cs`（证书签发/安装/续期） |
| `src/DeployOps.Web/src/api/` | `client.ts`（HTTP 请求封装）、`signalr.ts`（`/hubs/deploy` 连接）、`types.ts`（前后端契约类型） |
| `src/DeployOps.Web/src/stores/appStore.ts` | Zustand 全局 UI 状态（抽屉开关、主题、日志流状态等） |
| `src/DeployOps.Web/src/pages/` | 8 个路由页面：`DashboardPage`、`HostsPage`、`ProjectsPage`、`ProjectDetailPage`、`ProjectFilesPage`、`ServicesPage`、`NginxPage`、`CertbotPage` |
| `src/DeployOps.Web/src/components/` | `AppLayout`、各类弹窗、Monaco 编辑器（`NginxCodeEditor`、`ProjectCodeEditor`、`SystemdCodeEditor`）、抽屉（`DeployLogDrawer`、`JournalctlDrawer`、`ResizableRightDrawer`） |
| `tests/DeployOps.Tests/` | 单元与集成测试：`ApiIntegrationTests`、`SecurityTests`、`SyncEngineTests`、`SystemdAndTmuxTests`、`NginxTests`、`CertbotTests`、`HostAndProjectFilesTests`、`LoggingAndHostTests` |

### 4. 架构与核心数据流
- **桌面壳与开发态双模式**：桌面生产态由 `DeployOps.Desktop` 在进程内托管 `DeployOps.Server`（自动探测可用 `127.0.0.1` 端口），关闭窗口时在 `OnExit` 优雅停机。开发态 Vite 监听 `127.0.0.1:5173`，通过 `vite.config.ts` 将 `/api` 与 `/hubs`（`ws: true`）代理至 `http://127.0.0.1:5080`。
- **安全边界**：
  - 本地服务仅绑定 `127.0.0.1` 免登录；SSH 密码、私钥文本、Passphrase 及 `sudo` 密码通过 Windows DPAPI（`IDataProtectionProvider`，密钥目录 `%LocalAppData%\DeployOps\dpapi-keys`）加密存库，DTO 仅暴露 `hasPassword` 等布尔标记。
  - SSH 握手执行 TOFU 主机公钥指纹校验（`HostEntity.HostKeyFingerprint`），变更时阻断并需调用 `POST /api/hosts/{id}/trust-fingerprint` 显式确认。
  - 所有远端路径、unit 名、Nginx 相对路径、域名、证书名均需经 `PosixShellEscaper` 校验及单引号转义；文件上传（`ProjectFilesController.Upload`）限制单请求 `104_857_600` 字节（100 MB）。
- **增量同步与部署流水线**：
  1. `DeploymentsController.PreviewDiff` 调用 `ISyncEngine.ComputeDiffAsync`：本地并行计算 SHA-256（含 ELF 可执行魔数识别）并与远端单次 `python3`/`sha256sum` 扫描结果比对，双方均受 `ExcludeRuleMatcher` 过滤。
  2. `DeploymentsController.StartDeploy` 触发 `DeploymentPipelineService`：获取 `ProjectLockManager` 项目级锁 → 可选本地 `dotnet publish`（`LocalBuildRunner`）→ Pre-Deploy 钩子 → 可选停服与 `.tar.gz` 备份 → `TarGzPacker` 打包经 SFTP 单包传输并远端解压 → 可选清理受控多余文件 → `chmod +x` → 启服/重启 → Post-Deploy 钩子 → `HealthCheckService`（`systemctl is-active` + 可选 HTTP 探活）。全程通过 `/hubs/deploy` 推送实时日志。

### 5. 编码约定与设计模式
- **后端风格**：广泛使用 C# 主构造函数、`sealed` 类与不可变 `record` DTO；业务校验失败统一抛出 `DeployOpsException(code, message, statusCode)` 返回 `{ code, message }` JSON。
- **前后端契约**：`src/DeployOps.Server/Models/*.cs` 中的 `record` 与 `src/DeployOps.Web/src/api/types.ts` 保持严格 camelCase 字段一致。
- **前端状态与 UI 规范**：服务端数据由 `@tanstack/react-query` 管理（默认 `staleTime: 10_000`、`refetchOnWindowFocus: false`）；全局抽屉与主题状态由 `appStore.ts`（Zustand）管理；基于 Tailwind CSS v4 与 `@monaco-editor/react`（统一配置在 `monacoTheme.ts` 与 `logHighlight.ts`）。`npm.cmd run build` 强制执行 `tsc -b` 严格检查。
- **远端文本格式**：生成 Linux 配置文件（如 Nginx / systemd unit）必须使用 LF（`\n`）换行，禁止输出 `\r`。

### 6. 构建、测试与发布命令
> **提示**：Windows PowerShell 下请使用 `npm.cmd` 替代 `npm`，避免执行策略拦截。

- **浏览器开发联调**（后端 `:5080` + Vite `:5173`）：
  ```cmd
  scripts\dev.cmd
  ```
- **桌面端热更新联调**（WPF WebView2 指向 Vite `:5173`）：
  ```cmd
  scripts\dev-desktop.cmd
  ```
- **前端类型检查与构建**：
  ```cmd
  cd src\DeployOps.Web && npm.cmd run build
  ```
- **运行全部后端单元与集成测试**：
  ```cmd
  dotnet test DeployOps.sln
  ```
- **一键打包桌面端发布产物（生成 `dist\DeployOps\DeployOps.exe`）**：
  ```cmd
  scripts\package.cmd
  ```
- **可选：启动 Ubuntu SSH 测试容器**：
  ```cmd
  docker build -t deployops-test-ubuntu docker/test-ubuntu
  docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
  ```

### 7. 修改红线与联动检查清单（Guardrails）
1. **严禁绕过 `PosixShellEscaper`**：任何拼接进远端 Shell 的路径、systemd unit 名、Nginx 相对路径/日志名/备份 ID、域名或证书名，必须先经 `PosixShellEscaper` 校验与单引号转义，并在 `SecurityTests.cs` / `NginxTests.cs` / `CertbotTests.cs` 补充负向测试。
2. **严禁泄露凭据**：任何 DTO、Serilog 日志、SignalR 推流或异常消息不得输出明文或密文 SSH/sudo 凭据；`sudo -S` 标准输入密码必须经脱敏器替换为 `******`。
3. **不可破坏核心防线**：禁止移除 `ExcludeRuleMatcher` 在“本地上传”与“远端清理”上的双重过滤；禁止破坏 `ProjectsController` 中同主机 systemd unit 独占绑定校验（`SERVICE_ALREADY_BOUND` / HTTP 409）。
4. **跨层修改联动清单**：
   - 修改 `src/DeployOps.Server/Models/*.cs` 或控制器路由 → 同步更新 `src/DeployOps.Web/src/api/types.ts` 与 `client.ts`。
   - 修改 `DeployLogHub.cs` 事件名或负载 → 同步更新 `src/DeployOps.Web/src/api/signalr.ts` 及 `DeployLogDrawer.tsx` / `JournalctlDrawer.tsx`。
   - 新增或修改前端页面路由 → 同步更新 `src/DeployOps.Web/src/App.tsx` 与 `AppLayout.tsx` 导航。
   - 修改 `DeployOps.Server` 启动流程、配置或 Serilog 初始化 → 同步检查 `DeployOps.Desktop/App.xaml.cs`、`MainWindow.xaml.cs` 及依赖 `WebApplicationFactory<Program>` 的 `ApiIntegrationTests.cs`。