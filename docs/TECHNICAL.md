[← 返回 README](../README.md)

[English Overview](#english-overview) | [简体中文详细技术文档](#简体中文详细技术文档)

---

<a id="english-overview"></a>
## English Overview

**DeployOps** is a lightweight, self-hosted remote deployment and Linux service management platform designed for shipping artifacts from a local **Windows** development environment (primarily ASP.NET Core publish outputs) to remote **Ubuntu Linux** servers over SSH/SFTP.

### Architectural Highlights

- **Single-Host Desktop & Web Architecture**:
  - **`DeployOps.Desktop`** (`net10.0-windows`, WPF + Microsoft Edge `WebView2`) embeds **`DeployOps.Server`** (`net10.0`, ASP.NET Core) in-process, automatically probing an available loopback port (`127.0.0.1`) on startup and gracefully shutting down the server on exit.
  - **`DeployOps.Web`** (React 19 + TypeScript + Tailwind CSS + Vite + Monaco Editor) acts as the unified UI. In development, Vite (`127.0.0.1:5173`) proxies `/api` and `/hubs` to the backend (`127.0.0.1:5080`); in production, `FrontendPublish.targets` compiles the SPA into `wwwroot` for single-binary/single-folder delivery (`DeployOps.exe`).
- **Zero-External-Dependency Incremental Sync (`ISyncEngine`)**:
  - Combines parallel local SHA-256 hashing (with ELF executable detection) and single-roundtrip remote `python3`/`sha256sum` probing to compute real-time diffs without relying on WSL or external `rsync` binaries.
  - Packages added/modified files into a single `.tar.gz` stream via `System.Formats.Tar` and `GZipStream`, transferring over SFTP with progress reporting and dual-side Glob exclusion rules (`DotNet.Glob`).
- **End-to-End Linux Operations**:
  - **Deployment Pipeline**: Optional local `dotnet publish` build, Pre/Post remote hooks, optional `.tar.gz` backup, incremental sync, controlled extra-file cleanup, `chmod +x`, systemd restart, and `systemctl is-active` / HTTP health checks with real-time SignalR streaming (`/hubs/deploy`).
  - **Systemd & Tmux Migration**: Unit discovery (`custom` vs system-wide), protected service guards, bidirectional `.service` model/raw parsing (`ServiceUnitParser`) with `systemd-analyze verify`, `journalctl` log tailing, and `tmux` pane `#{pane_pid}` process-tree inspection for one-click migration.
  - **Nginx, Certbot & Remote Project Files**: Remote Nginx configuration management with automated backups and `nginx -t` validation, Let's Encrypt Certbot lifecycle management (issue, install, renew, auto-renew timer), and an SFTP-backed remote project file explorer/editor/transfer UI.
- **Security & Local Persistence**:
  - Local state is persisted in SQLite via Entity Framework Core (`DeployOpsDbContext`).
  - Sensitive host credentials (SSH password, private key text, passphrase, `sudo` password) are encrypted using **Windows DPAPI** (`Microsoft.AspNetCore.DataProtection`) and never returned in plaintext via API DTOs.
  - Remote shell inputs undergo strict POSIX escaping and validation (`PosixShellEscaper`), paired with TOFU (Trust On First Use) host key fingerprint verification.

### Quick Commands

```cmd
:: Package standalone desktop distribution -> dist\DeployOps\DeployOps.exe
scripts\package.cmd

:: Development mode (WPF WebView2 + Vite HMR)
scripts\dev-desktop.cmd

:: Browser-only development mode (Server :5080 + Vite :5173)
scripts\dev.cmd

:: Run backend unit & integration tests
dotnet test DeployOps.sln
```

---

<a id="简体中文详细技术文档"></a>
## 简体中文详细技术文档

### 1. 系统总体架构

DeployOps 采用 **“本地 Windows 桌面外壳 + 内嵌 ASP.NET Core 服务端 + React SPA + 远端 SSH/SFTP 代理执行”** 的分层架构。所有业务状态存储于本地，远端 Ubuntu 服务器无需常驻 Agent（仅依赖系统自带的 `sshd`、`python3`/`sha256sum`、`tar`、`systemd` 等基础工具）。

#### 1.1 系统组件协作图

```mermaid
flowchart TB
    subgraph WindowsClient["本地 Windows 运行环境 (127.0.0.1)"]
        subgraph DesktopShell["DeployOps.Desktop (WPF + WebView2)"]
            AppXaml["App.xaml.cs / MainWindow.xaml.cs"]
            WebView["Microsoft Edge WebView2 容器"]
        end

        subgraph WebSPA["DeployOps.Web (React 19 + TS + Tailwind + Monaco)"]
            Pages["页面模块 (Dashboard / Hosts / Projects / Services / Nginx / Certbot / Files)"]
            State["TanStack Query + Zustand (appStore)"]
            SignalRClient["@microsoft/signalr (/hubs/deploy)"]
        end

        subgraph ServerCore["DeployOps.Server (ASP.NET Core .NET 10)"]
            Host["DeployOpsServerHost (内嵌/独立托管)"]
            Controllers["REST Controllers (/api/*)"]
            Hub["DeployLogHub (/hubs/deploy)"]
            Logging["SerilogSetup + AppLogBuffer"]
            Security["DPAPI ICredentialProtector + PosixShellEscaper"]

            subgraph Services["核心业务服务层"]
                Pipeline["DeploymentPipelineService / LocalBuildRunner / HealthCheckService"]
                Sync["RealTimeHashTarSyncEngine / Local & Remote Scanner / TarGzPacker"]
                SSH["SshSessionFactory / RemoteCommandExecutor / HostProbeService"]
                Ops["SystemdServiceManager / TmuxMigrationService / NginxServiceManager / CertbotServiceManager / ProjectFileManager"]
            end

            DB[("本地 SQLite (DeployOpsDbContext)")]
            LocalFS["本地构建产物目录 & %LocalAppData%\\DeployOps"]
        end
    end

    subgraph RemoteLinux["远端 Ubuntu Linux 服务器"]
        SSHD["OpenSSH Daemon (SSH Exec + SFTP)"]
        RemoteTools["python3 / sha256sum / tar / ps / tmux"]
        AppDir["远端项目目录 & 备份归档"]
        Systemd["systemd & journalctl"]
        Nginx["Nginx (/etc/nginx)"]
        Certbot["Certbot (/etc/letsencrypt)"]
    end

    AppXaml -->|"进程内启动/关闭"| Host
    AppXaml -->|"加载本地回环 URL"| WebView
    WebView --- Pages
    Pages --> State
    State <-->|"REST JSON"| Controllers
    SignalRClient <-->|"WebSocket 实时推流"| Hub
    Controllers --> Services
    Hub --> Pipeline
    Services --> Security
    Services --> DB
    Services --> LocalFS
    Logging --> LocalFS

    SSH <-->|"SSH.NET (Password / PrivateKey / sudo -S)"| SSHD
    Sync --> SSH
    Pipeline --> SSH
    Ops --> SSH
    SSHD --> RemoteTools
    SSHD --> AppDir
    SSHD --> Systemd
    SSHD --> Nginx
    SSHD --> Certbot
```

#### 1.2 核心发布流水线时序图

```mermaid
sequenceDiagram
    actor User as 用户 (Web UI)
    participant API as DeploymentsController
    participant Lock as ProjectLockManager
    participant Pipe as DeploymentPipelineService
    participant Build as LocalBuildRunner
    participant Sync as RealTimeHashTarSyncEngine
    participant SSH as RemoteCommandExecutor / SFTP
    participant Hub as DeployLogHub (/hubs/deploy)
    participant DB as SQLite (DeployOpsDbContext)

    User->>API: POST /api/projects/{id}/deploy (StartDeployRequest)
    API->>Pipe: StartDeployAsync(projectId, req, "Manual")
    Pipe->>Lock: 获取项目级互斥锁
    Pipe->>DB: 创建 DeploymentRunEntity (记录起始状态)
    API-->>User: 202 Accepted { runId }

    par 异步流水线执行与实时推流
        opt req 启用本地构建且 Project.BuildEnabled
            Pipe->>Build: 执行本地 dotnet publish 等构建命令
            Build-->>Hub: 实时推送构建输出日志
        end

        opt PreDeployHook 非空
            Pipe->>SSH: 执行远端前置 Shell 钩子
        end

        opt Project.BoundServiceUnit 已配置
            Pipe->>SSH: 停止绑定 systemd 服务 (或按流水线策略执行)
        end

        opt Project.BackupBeforeDeploy
            Pipe->>SSH: 打包远端工作目录为 .tar.gz 备份至 BackupDir
        end

        Pipe->>Sync: 计算本地与远端 SHA-256 差异并打包变更文件
        Sync->>SSH: SFTP 上传单包 Tar.Gz 并推送传输进度至 Hub
        SSH->>SSH: 远端解压并应用权限 (chmod +x) 与受控清理
        Sync-->>DB: 写入 DeploymentFileChangeEntity 明细

        opt PostDeployHook 非空
            Pipe->>SSH: 执行远端后置 Shell 钩子
        end

        opt Project.BoundServiceUnit / HealthCheckUrl
            Pipe->>SSH: 启动/重启 systemd 服务并执行 systemctl / HTTP 探活
        end

        Pipe->>DB: 更新 DeploymentRunEntity (状态、统计计数、日志路径)
        Pipe-->>Hub: 推送最终状态与汇总事件
    end
```

---

### 2. 技术栈与依赖矩阵

仓库根目录通过 `global.json` 固定 .NET SDK 版本（`11.0.100`，`rollForward: latestFeature`），各子项目目标框架与依赖矩阵如下：

#### 2.1 后端与桌面端（.NET 10）

| 项目 / 层 | 组件 / NuGet 包 | 版本 | 职责说明 |
| :--- | :--- | :--- | :--- |
| **桌面外壳 (`DeployOps.Desktop`)** | `net10.0-windows` (WPF) | `.NET 10` | Windows 原生桌面窗口宿主，托管内置 ASP.NET Core 服务 (`OutputType: WinExe`) |
| | `Microsoft.Web.WebView2` | `1.0.4314.35` | 嵌入 Edge WebView2 渲染前端 SPA，支持开发/发布模式切换 |
| **后端服务 (`DeployOps.Server`)** | `Microsoft.NET.Sdk.Web` | `net10.0` | 提供 REST API、SignalR Hub、静态资源托管 (`wwwroot`) |
| | `SSH.NET` (`Renci.SshNet`) | `2026.0.1` | 纯托管 SSH 命令执行与 SFTP 文件传输客户端，零外部 SSH 客户端依赖 |
| | `Microsoft.EntityFrameworkCore.Sqlite` | `10.*` | 本地 SQLite 持久化引擎（服务器资产、项目、发布记录、文件变更、设置） |
| | `Microsoft.AspNetCore.OpenApi` | `10.0.15` | OpenAPI 文档元数据支持 |
| | `Microsoft.AspNetCore.DataProtection` | 内置框架 | 基于 Windows DPAPI 加密保护 SSH 密码、私钥、Passphrase 与 sudo 密码 |
| | `System.Formats.Tar` + `GZipStream` | 内置框架 | 本地变更文件流式打包为 POSIX 权限兼容的 `.tar.gz` 归档 |
| | `DotNet.Glob` | `3.1.3` | 解析项目 Glob 排除规则，作为本地扫描与远端清理双重防线 |
| | `Serilog.AspNetCore` | `11.0.0` | 结构化日志管线核心 |
| | `Serilog.Sinks.Console` | `6.1.1` | 控制台实时日志输出 |
| | `Serilog.Sinks.File` | `7.0.0` | 按天滚动文件落盘（默认保留 5 天） |
| **自动化测试 (`DeployOps.Tests`)** | `xunit` / `xunit.runner.visualstudio` | `2.9.3` / `3.1.4` | 单元测试与集成测试运行框架 |
| | `Microsoft.AspNetCore.Mvc.Testing` | `10.*` | WebApplicationFactory 集成测试宿主 |
| | `Microsoft.NET.Test.Sdk` | `17.14.1` | .NET 测试平台 SDK |
| | `coverlet.collector` | `6.0.4` | 测试代码覆盖率采集 |

#### 2.2 前端 SPA (`DeployOps.Web`)

| 类别 | 依赖包 | 版本 | 职责说明 |
| :--- | :--- | :--- | :--- |
| **核心运行时** | `react` / `react-dom` | `^19.2.0` | UI 组件渲染引擎 |
| | `react-router-dom` | `^7.13.0` | 前端路由（`/`, `/hosts`, `/projects`, `/projects/:id`, `/projects/:id/files`, `/services`, `/nginx`, `/certbot`） |
| **构建与类型检查** | `typescript` | `^5.9.0` | 严格模式静态类型检查（`strict: true`, `noUnusedLocals: true`） |
| | `vite` / `@vitejs/plugin-react` | `^7.3.0` / `^5.1.0` | 开发热更新（端口 `5173`，代理 `/api` 与 `/hubs` 至 `127.0.0.1:5080`）及生产构建 |
| | `tailwindcss` / `@tailwindcss/vite` | `^4.1.0` | Tailwind CSS v4 原子化样式与主题支持 |
| **状态与通信** | `@tanstack/react-query` | `^5.90.0` | 服务端数据缓存、失效刷新与轮询（默认 `staleTime: 10_000`） |
| | `zustand` | `^5.0.0` | 全局轻量前端状态管理（`src/stores/appStore.ts`） |
| | `@microsoft/signalr` | `^10.0.0` | SignalR 客户端，连接 `/hubs/deploy` 接收实时日志与进度 |
| **交互增强** | `@monaco-editor/react` | `^4.7.0` | Monaco 代码编辑器（封装于 `NginxCodeEditor`、`ProjectCodeEditor`、`SystemdCodeEditor`） |
| | `lucide-react` | `^0.562.0` | 线性矢量图标库 |

---

### 3. 核心模块与代码分层设计

#### 3.1 解决方案目录边界

| 路径 | 职责边界 |
| :--- | :--- |
| `src/DeployOps.Desktop/` | WPF 桌面外壳工程：`App.xaml.cs` 负责 Serilog 初始化、全局未捕获异常兜底与退出停机；`MainWindow.xaml.cs`、`NativeWindowHelper.cs` 负责窗口生命周期与 WebView2 宿主集成。 |
| `src/DeployOps.Server/Hosting/` | `DeployOpsServerHost.cs` 封装 WebApplication 构建与托管启动逻辑，供 `Program.cs`（独立后端）与 `DeployOps.Desktop`（进程内托管）共同复用。 |
| `src/DeployOps.Server/Logging/` | `SerilogSetup.cs` 定义日志目录解析、保留天数 (`LogRetentionDays`) 与 Sink 配置；`AppLogStream.cs` 提供内存环形缓冲区 (`AppLogBuffer`) 供前端实时查看程序运行日志。 |
| `src/DeployOps.Server/Security/` | `DeployOpsException.cs` 统一业务异常模型（错误码 + 状态码）；`PosixShellEscaper.cs` 负责 Shell 单引号转义及路径/服务名/域名/Nginx/Certbot 参数白名单校验；另包含 DPAPI 凭据保护接口 `ICredentialProtector`。 |
| `src/DeployOps.Server/Data/` | EF Core `DeployOpsDbContext` 及 `Entities/` 下的 5 个实体类。 |
| `src/DeployOps.Server/Controllers/` | 10 个 REST API 控制器，负责参数绑定、基础校验与调用服务层，不承载复杂远端 SSH 脚本拼接逻辑。 |
| `src/DeployOps.Server/Hubs/` | `DeployLogHub.cs` 提供 SignalR 实时日志与部署进度推送通道。 |
| `src/DeployOps.Server/Services/` | 按业务域拆分为 7 个子模块：`Ssh`、`Sync`、`Pipeline`、`ProjectFiles`、`Systemd`、`Tmux`、`Nginx`、`Certbot`。 |
| `src/DeployOps.Web/` | React SPA 前端，含 `api/`（REST 客户端与 SignalR 封装）、`stores/`、`pages/`、`components/`、`utils/`。 |
| `src/FrontendPublish.targets` | MSBuild 公共目标文件，供 `DeployOps.Server.csproj` 与 `DeployOps.Desktop.csproj` 引入，在发布时衔接前端构建产物打包进 `wwwroot`。 |
| `docker/test-ubuntu/` | 基于 `ubuntu:24.04` 的集成测试靶机镜像（预装 `openssh-server`, `python3`, `tmux`, `curl`, `sudo`）。 |

#### 3.2 服务端核心子模块拆解

1. **SSH 传输与主机探针 (`Services/Ssh/`)**
   - `SshSessionFactory.cs`：根据 `HostEntity` 中的 `AuthType`（密码、私钥文本、私钥文件路径 + Passphrase）创建并管理 `SSH.NET` 会话，集成 TOFU 指纹比对。
   - `RemoteCommandExecutor.cs`：统一封装远端命令执行，兼容 `root` 直连、普通用户 `sudo -n` 免密提权以及加密 `sudo` 密码通过 `sudo -S` 标准输入注入，并配合日志脱敏防止密码泄露。
   - `HostProbeService.cs` (`IHostProbeService`)：执行 `ProbeHostAsync`（采集 OS 版本、CPU/内存/磁盘、`.NET` 运行时、`python3`/`tar`/`systemctl`/`tmux`/`curl` 工具链就绪度及 SFTP 写读权限，结果序列化缓存至 `HostEntity.LastKnownOsInfo`）与 `GetLiveMetricsAsync`（主机实时监控指标）。

2. **实时增量同步引擎 (`Services/Sync/`)**
   - 接口与模型：`ISyncEngine` 与 `SyncModels.cs`。
   - `ExcludeRuleMatcher.cs`：内置默认预设排除规则 (`ExcludeRuleMatcher.DefaultPresets`)，基于 `DotNet.Glob` 同时拦截本地扫描与远端多余文件清理（保护 SQLite 数据库、生产配置文件、日志目录等）。
   - `LocalFileScanner.cs`：并行扫描本地发布目录，计算文件 SHA-256 并识别 ELF 可执行魔数。
   - `RemoteFileScanner.cs`：通过单次远端脚本（优先 `python3`，回退 `sha256sum`）计算远端目标目录文件哈希，实现实时比对与剪枝，避免清单文件漂移。
   - `SyncDiffCalculator.cs`：对比双端扫描结果，分类为新增、修改、删除、未变更与受保护跳过项，生成 `SyncDiffPreviewDto`。
   - `TarGzPacker.cs` & `RealTimeHashTarSyncEngine.cs`：将新增/修改文件打成单个 `.tar.gz` 流并保留 Unix 权限位，经由 SFTP 上传并实时回调传输字节进度，再在远端解压落盘。

3. **部署流水线与构建控制 (`Services/Pipeline/`)**
   - `ProjectLockManager.cs`：保证同一项目同一时间仅允许一个部署流水线运行，避免并发覆盖与端口/目录竞争。
   - `LocalBuildRunner.cs`：当项目启用本地构建且用户勾选时，执行本地构建命令（如 `dotnet publish`），流式输出日志并在非零退出码时立即熔断。
   - `HealthCheckService.cs`：部署完成后执行 `systemctl is-active` 服务状态检查及可选 `HealthCheckUrl` HTTP 探活（超时范围限制为 `5 ~ 300` 秒）。
   - `DeploymentPipelineService.cs` (`IDeploymentPipelineService`)：串联完整流水线（锁获取 → 持久化记录创建 → 本地构建 → Pre 钩子 → 停服 → 按需备份 → 增量同步 → 权限设置 → Post 钩子 → 启服与探活 → 文件变更明细落库），并支持通过 `CancelDeploy(runId)` 中断运行中的任务。

4. **远端项目文件管理 (`Services/ProjectFiles/`)**
   - `ProjectFileManager.cs` (`IProjectFileManager`)：围绕项目绑定主机的 `RemoteWorkDir` 提供 SFTP 目录浏览、文本内容读写、新建文件/目录、重命名、删除、大文件分流上传（控制器限制单文件最大 `100 MiB` = `104_857_600` 字节）以及单文件/归档流式下载（支持 `HttpContext.Response.RegisterForDisposeAsync` 自动清理临时资源）。

5. **systemd 治理与 tmux 迁移 (`Services/Systemd/`, `Services/Tmux/`)**
   - `ProtectedServicesGuard.cs`：识别系统关键基础服务，防止误停/误删关键系统守护进程。
   - `ServiceUnitParser.cs`：实现 INI 风格 `.service` 文件的双向解析 (`Parse`)、渲染 (`Render`)、局部补丁 (`Patch`) 与 ASP.NET Core 综合模板生成 (`CreateComprehensiveTemplate`)。
   - `SystemdServiceManager.cs` (`ISystemdServiceManager`)：支持 `custom` 与全部服务列表查询、源码读取、调用远端 `systemd-analyze verify` 进行预校验、保存并 `daemon-reload`、启停/重载/Enable/Disable 控制、二次确认删除及 `journalctl` 日志查询。
   - `TmuxProcessTreeParser.cs` & `TmuxMigrationService.cs` (`ITmuxMigrationService`)：扫描主机活跃 `tmux` 会话/窗格，沿 `#{pane_pid}` 向下追踪子进程树提取真实启动命令与工作目录，生成 `systemd` 迁移配置并在迁移时支持清理原 `tmux` 进程避免端口冲突。

6. **Nginx 与 Certbot 管理 (`Services/Nginx/`, `Services/Certbot/`)**
   - `NginxServiceManager.cs` (`INginxServiceManager`)：提供全局概览解析（二进制检测、运行状态、Worker 数量、`nginx -t` 状态、日志文件列表及 `sites-available`/`sites-enabled`/`conf.d`/`snippets` 结构化树）、内置配置模板渲染（`blank`, `reverse-proxy`, `aspnet-proxy`, `static-spa`, `https-proxy`, `snippet-proxy-headers`, `snippet-security-headers`）、修改前自动时间戳备份与一键回滚、`sites-enabled` 软链接切换、精确行号错误解析 (`ParseNginxErrorLine`)、完整配置转储 (`nginx -T`)、日志查看及 APT 安装支持。
   - `CertbotServiceManager.cs` (`ICertbotServiceManager`)：提供 Certbot 环境探测与安装、解析 `certbot certificates` 输出（兼容传统 `Domains:` 与新版 `Identifiers:` 字段及证书有效天数）、从 Nginx 配置提取合法 `server_name` 域名 (`ParseNginxServerNames`)、证书签发/更新、证书安装至 Nginx、证书吊销/删除（需确认证书名）、手动续期及自动续期定时器配置。

---

### 4. 数据模型、存储与状态管理

#### 4.1 本地 SQLite 实体模型 (`DeployOpsDbContext`)

数据库由 Entity Framework Core (`Microsoft.EntityFrameworkCore.Sqlite`) 管理，包含以下核心实体（基于控制器与上下文源码可直接验证的字段）：

1. **`HostEntity` (`DbSet<HostEntity> Hosts`)**
   - 标识与连接：`Id`、`Name`、`Address`、`Port`（默认 `22`，校验区间 `1..65535`）、`Username`、`AuthType`（`Password` / `PrivateKeyText` / `PrivateKeyFile`）。
   - 加密凭据字段：`EncryptedPassword`、`EncryptedPrivateKey`、`PrivateKeyPath`、`EncryptedPassphrase`、`UseSudo`、`EncryptedSudoPassword`（全部敏感内容经 DPAPI 加密存储）。
   - 信任与探针缓存：`HostKeyFingerprint`（当 `Address` 或 `Port` 变更时自动清空强制重新验证）、`LastKnownOsInfo`（JSON 序列化的 `HostProbeResultDto`）、`LastProbedAt`、`CreatedAt`、`UpdatedAt`。

2. **`ProjectEntity` (`DbSet<ProjectEntity> Projects`)**
   - 关联关系：`Id`、`HostId`（外键关联 `HostEntity`，删除 Host 时若存在关联 Project 将返回 `409 Conflict`）、`Host`、`Name`。
   - 路径与服务绑定：`LocalPublishDir`、`RemoteWorkDir`、`BoundServiceUnit`（同一主机下不允许不同项目重复绑定相同的 systemd unit，冲突时抛出 `SERVICE_ALREADY_BOUND` / `409`）。
   - 同步与构建策略：`ExcludeRulesJson`、`CleanRemoteExtraFiles`、`BackupBeforeDeploy`、`BackupDir`、`BuildEnabled`、`BuildWorkingDir`、`BuildCommand`、`PreDeployHook`、`PostDeployHook`、`ExecutablePathsJson`。
   - 探活配置：`HealthCheckUrl`、`HealthCheckTimeoutSec`（限制 `5..300`，默认 `30`）、`CreatedAt`、`UpdatedAt`。

3. **`DeploymentRunEntity` (`DbSet<DeploymentRunEntity> DeploymentRuns`)**
   - 运行标识：`Id`（字符串 `runId`）、`ProjectId`、`Project`、`TriggerType`（如 `"Manual"`）、`Status`、`CurrentStage`。
   - 执行标记与统计：`IncludedLocalBuild`、`CleanedExtraFiles`、`BackupArchivePath`、`AddedCount`、`ModifiedCount`、`DeletedCount`、`UnchangedCount`、`SkippedProtectedCount`、`TransferredBytes`。
   - 诊断与时间：`ErrorMessage`、`SummaryLog`、`LogFilePath`、`StartedAt`、`FinishedAt`、`FileChanges`。

4. **`DeploymentFileChangeEntity`**
   - 明细字段：`Id`、`RelativePath`、`ChangeType`、`FileSize`、`Sha256`（归属于 `DeploymentRunEntity.FileChanges`）。

5. **`AppSettingEntity`**
   - 位于 `src/DeployOps.Server/Data/Entities/AppSettingEntity.cs`，用于持久化应用级键值配置。

#### 4.2 凭据脱敏 DTO 边界

以 `HostsController.ToDto` 为例，服务端返回的 `HostDto` 严格剥离所有密文和明文凭据，仅向前端暴露布尔状态位：
- `hasPassword`、`hasPrivateKey`、`hasSudoPassword`、`hasPassphrase`（分别由 `!string.IsNullOrEmpty(Encrypted*)` 计算）；
- `Update` 接口通过 `ClearPassword`、`ClearPrivateKey`、`ClearPassphrase`、`ClearSudoPassword` 显式清除字段，留空则保留现有数据库密文。

#### 4.3 前端状态管理与路由 (`DeployOps.Web`)

- **路由架构 (`App.tsx`)**：全部页面嵌套于 `AppLayout` 下，包含：
  - `/` (`DashboardPage`)
  - `/hosts` (`HostsPage`)
  - `/projects` (`ProjectsPage`)
  - `/projects/:id` (`ProjectDetailPage`)
  - `/projects/:id/files` (`ProjectFilesPage`)
  - `/services` (`ServicesPage`)
  - `/nginx` (`NginxPage`)
  - `/certbot` (`CertbotPage`)
- **状态分层**：
  - **服务端状态**：统一由 `@tanstack/react-query` (`QueryClient`) 管理，设置 `staleTime: 10_000` 并关闭窗口聚焦自动重拉（`refetchOnWindowFocus: false`），避免 SSH 频繁探测主机。
  - **客户端全局 UI 状态**：由 `Zustand` (`src/stores/appStore.ts`) 管理跨页面共享状态（如实时日志抽屉开关、当前关注的部署 `runId` 等）。
  - **实时订阅**：`src/api/signalr.ts` 封装 `@microsoft/signalr` 连接 `/hubs/deploy`，驱动 `DeployLogDrawer` 与部署进度展示。

---

### 5. 核心 API 接口与关键业务流程

所有后端接口均以 JSON 格式通信，统一遵循 REST 语义及自定义业务异常响应格式。

#### 5.1 控制器端点总览

| 业务域 | 方法与路径 | 核心功能说明 |
| :--- | :--- | :--- |
| **服务器资产 (`HostsController`)** | `GET /api/hosts`、`GET /api/hosts/{id}` | 获取服务器列表与详情（按 `UpdatedAt` 倒序） |
| | `POST /api/hosts`、`PUT /api/hosts/{id}`、`DELETE /api/hosts/{id}` | 创建、更新（变更地址/端口自动清空指纹）、删除（被项目引用时返回 `409`） |
| | `POST /api/hosts/{id}/test` | 触发 SSH/SFTP 连通性、环境与 sudo 权限探测 |
| | `GET /api/hosts/{id}/metrics` | 获取主机实时监控指标 (`HostLiveMetricsDto`) |
| | `POST /api/hosts/{id}/trust-fingerprint` | 手动确认并更新 TOFU 主机公钥指纹 |
| **应用项目 (`ProjectsController`)** | `GET /api/projects/default-excludes` | 返回内置 Glob 保护规则预设 |
| | `GET /api/projects`、`GET /api/projects/{id}` | 查询项目配置并聚合最近一次 `DeploymentRun` 状态 |
| | `POST /api/projects`、`PUT /api/projects/{id}`、`DELETE /api/projects/{id}` | 创建/更新/删除项目，校验远端目录与同主机下服务绑定唯一性 |
| **本地文件系统 (`FileSystemController`)** | `GET /api/fs/browse?path=` | 浏览本地磁盘驱动器与子目录（过滤系统目录） |
| | `POST /api/fs/validate` | 校验本地发布目录有效性并统计文件数（上限计数 `1000+`） |
| **增量同步与发布 (`DeploymentsController`)** | `POST /api/projects/{id}/diff-preview` | 计算本地与远端实时哈希差异预览 |
| | `POST /api/projects/{id}/deploy` | 异步触发部署流水线，返回 `202 Accepted` 及 `runId` |
| | `POST /api/deployments/{runId}/cancel` | 请求取消正在执行的发布任务 |
| | `GET /api/deployments/recent`、`GET /api/projects/{id}/deployments` | 查询全局最近（`1..100`）或单项目发布历史 |
| | `GET /api/deployments/{runId}`、`GET /api/deployments/{runId}/log` | 获取发布详情（含文件变更列表）与完整日志文件文本 |
| **远端项目文件 (`ProjectFilesController`)** | `GET /api/projects/{projectId}/files?path=` | 列出远端工作目录下指定相对路径的目录内容 |
| | `GET /PUT /api/projects/{projectId}/files/content` | 读取与保存远端文本文件内容 |
| | `POST /api/projects/{projectId}/files/entry`、`POST .../rename`、`DELETE .../entry` | 创建文件/目录、重命名、删除条目 |
| | `POST /api/projects/{projectId}/files/upload` | 上传文件至远端项目目录（限制 `100 MiB`） |
| | `GET /api/projects/{projectId}/files/download?path=&archive=` | 下载单文件或打包归档下载 |
| **systemd 管理 (`SystemdController`)** | `GET /api/hosts/{hostId}/services?scope=custom` | 列出主机上的自定义或全量系统服务 |
| | `GET /api/hosts/{hostId}/services/{unit}/source` | 读取 `.service` 单元原文与解析模型 |
| | `POST /api/hosts/{hostId}/services/parse`、`render`、`patch` | `.service` 文本与结构化模型双向转换及补丁合成 |
| | `GET /api/systemd/template/aspnet`、`POST /api/systemd/template` | 生成 ASP.NET Core 推荐 `.service` 模板 |
| | `POST /api/hosts/{hostId}/services/verify` | 调用远端 `systemd-analyze verify` 验证单元语法 |
| | `PUT /api/hosts/{hostId}/services/{unit}`、`DELETE .../{unit}` | 保存应用单元配置或删除（需 `confirmUnitName`） |
| | `POST /api/hosts/{hostId}/services/{unit}/action` | 执行 `start`/`stop`/`restart`/`reload`/`enable`/`disable` |
| | `GET /api/hosts/{hostId}/services/{unit}/logs?lines=200&errorsOnly=false` | 查看 `journalctl` 服务日志 |
| **tmux 迁移 (`TmuxController`)** | `GET /api/hosts/{hostId}/tmux/panes` | 扫描主机活跃 tmux pane 及其进程树 |
| | `POST /api/hosts/{hostId}/tmux/migrate` | 一键将 tmux 进程迁移托管为 systemd 服务 |
| **Nginx 管理 (`NginxController`)** | `GET /api/hosts/{hostId}/nginx` | 获取 Nginx 安装状态、服务状态、配置文件树与日志列表 |
| | `GET /PUT/DELETE /api/hosts/{hostId}/nginx/file` | 读取、保存（自动备份与 `nginx -t` 校验）及删除配置文件 |
| | `POST /api/hosts/{hostId}/nginx/files`、`files/rename`、`sites/toggle` | 新建配置（支持模板）、重命名、启用/禁用站点软链接 |
| | `GET /api/hosts/{hostId}/nginx/backups`、`backups/{backupId}`、`POST .../restore` | 查看、预览与恢复配置文件历史备份 |
| | `POST /api/hosts/{hostId}/nginx/test`、`service/action`、`install` | 执行 `nginx -t`、启停重载服务及安装 Nginx |
| | `GET /api/hosts/{hostId}/nginx/dump`、`logs` | 获取 `nginx -T` 全量转储或 `error.log`/`access.log` 尾部日志 |
| **Certbot 管理 (`CertbotController`)** | `GET /api/hosts/{hostId}/certbot` | 获取 Certbot 安装状态、证书列表及自动续期定时器状态 |
| | `POST /api/hosts/{hostId}/certbot/certificates`、`{certName}/install`、`DELETE .../certificates/{certName}` | 签发/更新证书、安装证书到 Nginx、删除/吊销证书 |
| | `POST /api/hosts/{hostId}/certbot/renew`、`install`、`auto-renew` | 执行续期、安装 Certbot 及配置自动续期定时器 |
| **程序运行日志 (`AppLogsController`)** | `GET /api/app-logs/recent?take=300` | 获取内存缓冲实时日志（`20..1000` 条）及磁盘日志文件列表 |
| | `GET /api/app-logs/files/{fileName}` | 读取指定 `deployops-*.log` 文件内容 |
| | `POST /api/app-logs/open-folder` | 在 Windows 资源管理器中打开本地日志目录 |

#### 5.2 异常与状态码处理机制

业务层统一抛出 `DeployOpsException(string code, string message, int statusCode = 400)`，结合标准 ASP.NET Core 响应码：
- `400 Bad Request`：参数格式非法、路径/域名/服务名未通过白名单校验（如 `INVALID_HOST`, `INVALID_PROJECT`, `INVALID_FINGERPRINT`, `INVALID_LOG_FILE`, `MISSING_UPLOAD_FILE`）。
- `403 Forbidden`：本地目录枚举遇到 `UnauthorizedAccessException` (`ACCESS_DENIED`)。
- `404 Not Found`：资源不存在（`HOST_NOT_FOUND`, `PROJECT_NOT_FOUND`, `RUN_NOT_FOUND`, `DIR_NOT_FOUND`, `LOG_FILE_NOT_FOUND`）。
- `409 Conflict`：服务器仍绑定有项目不允许删除（`HOST_IN_USE`），或同一主机上多个项目重复绑定同一 systemd 服务（`SERVICE_ALREADY_BOUND`）。

---

### 6. 安全设计与边界保障

DeployOps 面向单机本地操作与远端 root/sudo 运维场景，构建了多层纵深防御体系：

1. **本地监听与免登录边界**：
   - 服务端仅绑定本地回环地址 `127.0.0.1`（桌面模式动态分配空闲回环端口），不暴露至外部局域网或公网，免除额外账号体系负担。
2. **凭据加密存储与零回传**：
   - 所有 SSH 密码、私钥文本、Passphrase 及 `sudo` 密码通过 ASP.NET Core `IDataProtectionProvider` + Windows DPAPI（密钥持久化于 `%LocalAppData%\DeployOps\dpapi-keys`）加密写入 SQLite。
   - API 层仅下发 `hasPassword` 等布尔标记，密文与明文均不离开服务端。
3. **TOFU 主机公钥指纹校验**：
   - 首次连接记录远端公钥指纹至 `HostEntity.HostKeyFingerprint`；连接时若指纹不匹配则立即阻断，必须由用户在前端显式调用 `POST /api/hosts/{id}/trust-fingerprint` 后方可继续；同时当修改主机 `Address` 或 `Port` 时自动重置已存储指纹。
4. **POSIX 命令注入与路径穿越防护 (`PosixShellEscaper`)**：
   - 对远端目录 (`ValidateRemoteDirectory`)、systemd 单元名 (`ValidateUnitName`)、Nginx 相对路径 (`ValidateNginxRelativePath`：拒绝绝对路径、`..`、`.git`、空格、特殊字符、超长路径)、Nginx 日志文件名 (`ValidateNginxLogFileName`)、备份 ID (`ValidateNginxBackupId`：严格匹配 `yyyyMMdd-HHmmss-fff` 格式)、Certbot 域名 (`ValidateDomainName`：拒绝 `localhost`、IP、通配符、`..` 及非法字符)、证书名 (`ValidateCertName`) 及邮箱 (`ValidateEmail`) 实施严格正则/白名单校验与 POSIX 单引号转义。
   - `AppLogsController.ReadFile` 同时校验 `^deployops-[a-zA-Z0-9_.-]+\.log$` 与 `Path.GetFullPath` 前缀归属，防止本地日志读取接口发生路径穿越。
5. **交互提权与日志脱敏**：
   - 远端通过 `sudo -S` 标准输入注入密码，同时内置脱敏机制将流式输出、异常信息与落库日志中的明文凭据替换为掩码。
6. **高危操作保护与二次确认**：
   - **同步双重防线**：Glob 排除规则同时作用于上传扫描与远端清理阶段，防止误删远端 SQLite `.db`、`appsettings.Production.json` 与运行日志。
   - **关键资产保护**：`ProtectedServicesGuard` 保护系统关键 systemd 单元；`NginxServiceManager.IsProtectedFile` 保护 `nginx.conf`、`proxy_params`、`fastcgi_params`、`fastcgi.conf`、`uwsgi_params`、`scgi_params`、`mime.types` 等核心文件；删除 systemd 服务、Nginx 配置或 Certbot 证书均要求在参数中传入精确确认名（`confirmUnitName` / `confirmRelativePath` / `confirmCertName`）。

---

### 7. 构建、测试、部署与常见问题排错

#### 7.1 环境要求与构建发布命令

- **开发环境要求**：`.NET SDK`（`global.json` 指定 `11.0.100`，项目目标框架为 `net10.0` / `net10.0-windows`）、`Node.js` + `npm.cmd`。
- **一键打包桌面端（生产交付）**：
  ```cmd
  scripts\package.cmd
  ```
  生成完整便携目录 `dist\DeployOps\`，直接运行 `dist\DeployOps\DeployOps.exe` 即可启动（支持通过 `DeployOps.iss` 进一步制作 Windows 安装包）。
- **前端独立构建与类型检查**：
  ```cmd
  cd src\DeployOps.Web
  npm.cmd install
  npm.cmd run build
  ```
- **开发模式联调**：
  - WPF 桌面壳 + Vite 热更新（WebView2 指向 `http://127.0.0.1:5173`）：
    ```cmd
    scripts\dev-desktop.cmd
    ```
  - 纯浏览器联调（服务端 `http://127.0.0.1:5080` + Vite `http://127.0.0.1:5173`）：
    ```cmd
    scripts\dev.cmd
    ```

#### 7.2 自动化测试与 Docker 测试靶机

- **运行完整后端测试套件**（覆盖安全校验 `SecurityTests`、同步引擎 `SyncEngineTests`、API 集成 `ApiIntegrationTests`、Nginx/Certbot 解析与校验 `NginxTests`/`CertbotTests`、Systemd/Tmux `SystemdAndTmuxTests`、主机/文件管理与日志 `HostAndProjectFilesTests`/`LoggingAndHostTests`）：
  ```cmd
  dotnet test DeployOps.sln
  ```
- **启动本地 Docker Ubuntu 测试服务器**：
  ```cmd
  docker build -t deployops-test-ubuntu docker/test-ubuntu
  docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
  ```
  预置测试账号：`root` / `rootpass`，以及 sudo 普通用户 `deploy` / `deploypass`。

#### 7.3 常见问题排错指南

| 现象 / 问题 | 根因分析 | 排查与解决方案 |
| :--- | :--- | :--- |
| **PowerShell 下运行 `npm` 报 `UnauthorizedAccess` / 脚本执行被禁止** | Windows 系统执行策略拦截未签名的 `npm.ps1` | 始终使用 `npm.cmd`（如 `npm.cmd run build`）或仓库提供的 `scripts\*.cmd` 脚本，不要直接调用 `npm`。 |
| **应用闪退或界面无响应，需定位本地异常** | WPF UI 线程、后台 Task 或 ASP.NET Core 管线异常 | 前往 `%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`（默认保留 5 天）查看完整 Serilog 异常栈，或在 UI 中通过“程序运行日志”调用 `/api/app-logs/open-folder` 打开目录。 |
| **连接服务器报主机指纹不一致** | 远端服务器重装系统、SSH 密钥轮换或目标 IP 发生漂移 | 核实远端主机真实性后，在主机详情界面点击确认更新信任指纹（调用 `POST /api/hosts/{id}/trust-fingerprint`）。 |
| **普通用户部署/管理 Nginx/systemd 失败** | 未配置 `NOPASSWD` sudo 规则且未填写 `sudo` 密码 | 在主机编辑页勾选 `UseSudo` 并填写 `SudoPassword`（使用 `sudo -S` 注入），或在目标主机 `/etc/sudoers` 中为该用户配置免密权限；可先点击“测试连接”验证 sudo 状态。 |
| **编辑项目时提示 `SERVICE_ALREADY_BOUND` (409)** | 同一台主机上已有另一个项目绑定了相同的 `BoundServiceUnit` | 检查同主机下的其他项目配置，确保每个 systemd `.service` 单元只由一个 DeployOps 项目纳管。 |
| **Nginx 保存失败并定位到具体行号** | 保存前自动执行 `nginx -t` 检测到语法错误 | 根据 `NginxServiceManager.ParseNginxErrorLine` 返回的错误行号在 Monaco 编辑器中修正语法；若需恢复修改前版本，可在“历史备份”中恢复对应时间戳快照。 |
| **远端同步耗时较长或退化为全量扫描** | 目标 Ubuntu 缺少 `python3` 且工具链受限 | 使用主机“测试连接”确认远端已安装 `python3` 与 `tar`，并合理配置 Glob 排除规则跳过 `logs/**`、大体积静态资源或本地数据库文件。 |