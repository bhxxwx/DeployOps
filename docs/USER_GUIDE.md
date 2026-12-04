[← 返回 README / Back to README](../README.md)

# DeployOps User Guide / 用户使用手册

**Language / 语言导航：** [English Overview](#english-overview) | [简体中文完整手册](#简体中文完整手册)

---

<a id="english-overview"></a>
## English Overview

[Switch to 简体中文完整手册 ↓](#简体中文完整手册)

### What is DeployOps?
**DeployOps** is a lightweight, self-hosted Windows desktop & web workbench (`DeployOps.exe`, powered by WPF + Microsoft Edge WebView2 + embedded ASP.NET Core) designed for incremental deployment and service governance from a **local Windows development environment** (such as ASP.NET Core publish artifacts) to **remote Ubuntu Linux servers** over SSH/SFTP.

### Key Capabilities
- **Zero External Windows Dependencies**: Uses pure `.NET` SHA-256 hashing + real-time remote scanning (`python3`/`sha256sum`) + single-archive `Tar.Gz` streaming over SFTP. No WSL or `cwRsync` required.
- **Encrypted Asset & Credential Storage**: SSH passwords, private keys, passphrases, and `sudo` passwords are encrypted with **Windows DPAPI** (`%LocalAppData%\DeployOps\dpapi-keys`) in local SQLite, with TOFU (Trust On First Use) host key fingerprint protection.
- **Automated Deployment Pipeline**: Optional local `dotnet publish` pre-build, Pre/Post remote Shell hooks, pre-deploy `.tar.gz` backup, incremental file sync with Glob exclusion rules, automatic `chmod +x`, service restart, and dual health checks (`systemctl` + HTTP).
- **Full Remote Operations Workbench**:
  - **Hosts (`/hosts`)**: Manage Ubuntu targets, run one-click SSH/SFTP/environment probes, and view live host metrics.
  - **Projects (`/projects`)**: Configure sync directories, Glob protection rules, build commands, hooks, preview file diffs, and run deployments with a real-time SignalR log drawer.
  - **Remote Project Files (`/projects/:id/files`)**: Browse, edit, upload (up to 100 MB), download (file or archive), rename, and delete files inside the remote project directory.
  - **systemd & tmux (`/services`)**: Discover services, edit `.service` units visually or via Monaco Editor, validate with `systemd-analyze verify`, view `journalctl` logs, and migrate running `tmux` processes into `systemd` services.
  - **Nginx (`/nginx`)**: Install Nginx (`apt`), edit configurations with syntax highlighting and templates, toggle sites (`sites-available` / `sites-enabled`), manage backups, run `nginx -t`, control the service, and tail Nginx logs.
  - **Certbot (`/certbot`)**: Install Certbot, issue/renew/revoke Let's Encrypt SSL certificates, apply certificates to Nginx, and configure automatic renewal timers.

### Quick Start
1. **Package & Run Desktop App**:
   ```cmd
   scripts\package.cmd
   dist\DeployOps\DeployOps.exe
   ```
   > [!TIP]
   > If Windows PowerShell execution policy blocks `.ps1` scripts, always use `npm.cmd` or the repository's `.cmd` scripts.
2. **Development Mode (Optional)**:
   - Desktop shell hot-reload (`http://127.0.0.1:5173`): `scripts\dev-desktop.cmd`
   - Browser dev mode (Backend `5080` + Vite `5173`): `scripts\dev.cmd`
3. **Optional Docker Test Target**:
   ```cmd
   docker build -t deployops-test-ubuntu docker/test-ubuntu
   docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
   ```
   Test accounts: `root` / `rootpass`, or sudo user `deploy` / `deploypass`.

For complete step-by-step instructions, best practices, and troubleshooting, please read the [简体中文完整手册](#简体中文完整手册).

---

<a id="简体中文完整手册"></a>
## 简体中文完整手册

[↑ Back to English Overview](#english-overview)

### 目录
1. [产品简介与适用场景](#1-产品简介与适用场景)
2. [安装与首次启动](#2-安装与首次启动)
3. [初始化配置指南](#3-初始化配置指南)
4. [核心功能分步操作教程](#4-核心功能分步操作教程)
   - [4.1 仪表盘与实时状态总览（Dashboard）](#41-仪表盘与实时状态总览dashboard)
   - [4.2 服务器资产管理与环境探测（Hosts）](#42-服务器资产管理与环境探测hosts)
   - [4.3 应用项目配置（Projects）](#43-应用项目配置projects)
   - [4.4 差异预览与自动化部署流水线（Deploy）](#44-差异预览与自动化部署流水线deploy)
   - [4.5 远端项目文件管理（Project Files）](#45-远端项目文件管理project-files)
   - [4.6 systemd 服务管理与 tmux 一键迁移（Services）](#46-systemd-服务管理与-tmux-一键迁移services)
   - [4.7 Nginx 配置与站点管理（Nginx）](#47-nginx-配置与站点管理nginx)
   - [4.8 Certbot HTTPS 证书管理（Certbot）](#48-certbot-https-证书管理certbot)
5. [进阶技巧与最佳实践](#5-进阶技巧与最佳实践)
6. [常见问题排查（FAQ）](#6-常见问题排查faq)

---

### 1. 产品简介与适用场景

**DeployOps** 是一款专为 **本地 Windows 开发机 → 远端 Ubuntu Linux 服务器** 打造的轻量级自托管部署与运维桌面工作台。

它通过原生桌面程序 `DeployOps.exe`（WPF + Microsoft Edge WebView2 内嵌 ASP.NET Core 后端）运行在本地电脑上，帮你把繁琐的“本地打包 → 手动压缩上传 → SSH 连上去停服务、解压、改权限、重启、改 Nginx、申请 HTTPS 证书”流程，整合为安全、可视、增量的自动化工作流。

**典型适用场景**：
- 个人开发者或小团队从 Windows 本机向 Ubuntu 服务器高频发布 ASP.NET Core、前端静态站点（SPA）或其他服务端程序；
- 需要避免在 Windows 上折腾 WSL / `cwRsync`，希望开箱即用实现高速增量文件同步；
- 希望在统一界面中完成服务器管理、远程文件微调、`systemd` 服务托管、`tmux` 进程转正、`Nginx` 反代配置以及 `Certbot` HTTPS 证书签发与续期。

---

### 2. 安装与首次启动

#### 2.1 运行环境要求
- **本地电脑（控制端）**：
  - 操作系统：Windows（支持 WPF 与 Windows DPAPI 凭据加密）
  - 浏览器内核：Microsoft Edge WebView2 Runtime（Windows 10/11 通常已内置）
  - 如从源码打包或开发运行：需安装 `.NET 10 SDK`（仓库根目录 `global.json` 配置兼容环境）与 `Node.js`
  - 如需使用“本地前置构建”功能：需在本地安装对应项目所需的 `dotnet` CLI 工具链
- **远端服务器（受管端）**：
  - 操作系统：Ubuntu Linux（支持 `systemd`）
  - 必需服务：已开启 SSH / SFTP 服务
  - 推荐工具链：`python3`（用于远端高速目录哈希扫描，若缺失会自动尝试 `sha256sum`）、`tar`、`systemctl`、`curl`、`tmux`（使用迁移向导时需要）

#### 2.2 获取与启动方式

**方式一：打包并运行桌面版（推荐日常使用）**
1. 在项目根目录打开终端（CMD），运行一键打包脚本：
   ```cmd
   scripts\package.cmd
   ```
2. 等待构建完成后，进入生成目录 `dist\DeployOps\`。
3. 双击运行 **`DeployOps.exe`** 即可启动桌面应用。程序会自动在本地回环地址（`127.0.0.1`）探测可用端口并托管内置服务，关闭窗口时自动优雅释放端口。

> [!TIP]
> 如果你在 Windows PowerShell 中运行命令时遇到脚本策略拦截 `npm.ps1`（报错 `UnauthorizedAccess`），请改用 **`npm.cmd`** 或直接运行仓库提供的 **`.cmd`** 脚本（如 `scripts\package.cmd`）。

**方式二：开发联调模式（适合二次开发）**
- **桌面壳热更新联调**（WPF WebView2 指向前端 `http://127.0.0.1:5173`）：
  ```cmd
  scripts\dev-desktop.cmd
  ```
- **纯浏览器开发联调**（后端 `http://127.0.0.1:5080` + Vite `http://127.0.0.1:5173`）：
  ```cmd
  scripts\dev.cmd
  ```

**方式三：启动本地 Docker Ubuntu 测试容器（可选，用于体验或演练）**
如果你暂时没有空闲的线上 Ubuntu 服务器，可以先用仓库自带的测试镜像快速演练：
```cmd
docker build -t deployops-test-ubuntu docker/test-ubuntu
docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
```
- 容器地址：`127.0.0.1`，SSH 端口：`2222`
- 内置测试账号：`root` / `rootpass`，或带 `sudo` 权限的普通用户 `deploy` / `deploypass`

#### 2.3 首次打开检查
启动 `DeployOps.exe` 后，你会直接进入主工作台界面（仪表盘 Dashboard）。
- 本程序仅监听本地回环地址 `127.0.0.1`，**无需注册或登录账号**，打开即可使用。
- 左侧/顶部导航栏包含各核心功能入口：仪表盘（`/`）、服务器管理（`/hosts`）、应用项目（`/projects`）、服务管理（`/services`）、Nginx（`/nginx`）、Certbot（`/certbot`），以及程序运行日志与实时部署终端入口。

![PixPin 2026 12 04 19 59 23](./images/PixPin_2026-12-04_19-59-23.png)
---

### 3. 初始化配置指南

首次使用 DeployOps 部署项目前，建议先完成以下 3 项初始化准备：

1. **确认本地凭据与日志存储位置正常**
   - DeployOps 会自动在当前 Windows 用户的本地应用数据目录下创建密钥环与日志目录：
     - DPAPI 密钥目录：`%LocalAppData%\DeployOps\dpapi-keys`
     - 运行日志目录：`%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`（按天滚动，默认保留 5 天）
   - 无需手动修改配置文件，保持当前 Windows 用户目录可写即可。

2. **准备远端 Ubuntu 服务器的连接凭据**
   - 如果使用 `root` 登录：确认服务器允许对应的密码或 SSH 私钥认证。
   - 如果使用普通用户（如 `deploy`）：若需要 DeployOps 帮你创建系统服务、写入 `/var/www/...` 或管理 Nginx/Certbot，请开启 **`UseSudo`**，并配置好服务器上的 `NOPASSWD` 免密 sudo，或在 DeployOps 中填入 `sudo` 密码（系统会使用 DPAPI 加密保存，并在执行时通过 `sudo -S` 注入且自动脱敏）。

3. **确认远端服务器公钥指纹（TOFU 安全机制）**
   - 首次连接某台新服务器时，DeployOps 会记录其 SSH 公钥 SHA-256 指纹。
   - 之后每次连接都会比对指纹；若服务器端重装系统或 IP 变更导致指纹不一致，系统会主动拦截并提示确认，防止误连或中间人攻击。

---

### 4. 核心功能分步操作教程

#### 4.1 仪表盘与实时状态总览（Dashboard）

进入应用默认展示仪表盘（路由 `/`），用于快速掌握全局资产与最近动态：
1. 查看已纳管的服务器数量、应用项目概况以及最近发布的执行记录列表（默认展示最近发布运行摘要，含成功/失败状态、文件变更统计及耗时）。
2. 在主机关联监控区域可查看服务器的实时资源指标（CPU、内存、磁盘等，由主机实时监控接口提供）。
3. 点击任意最近发布记录可快速定位到对应项目或展开详情与完整日志。

![PixPin 2026 12 04 19 59 23 200048](./images/PixPin_2026-12-04_19-59-23-200048.png)

---

#### 4.2 服务器资产管理与环境探测（Hosts）

所有远程部署、服务控制、Nginx 与证书操作都依赖于先录入一台目标服务器。

**步骤 1：新增服务器**
1. 切换到 **服务器管理（`/hosts`）** 页面，点击新建服务器按钮。
2. 填写基础连接信息：
   - **服务器名称**：便于识别的别名（如 `生产主节点`、`测试 Ubuntu`）。
   - **服务器地址与端口**：IP 或域名，SSH 端口默认 `22`（若使用本机 Docker 测试容器请填 `127.0.0.1` 和 `2222`）。
   - **登录用户名**：如 `root` 或 `deploy`。
3. 选择 **认证方式（AuthType）**：
   - **密码认证（`Password`）**：直接输入 SSH 登录密码。
   - **私钥文本（`PrivateKeyText`）**：粘贴私钥内容；若私钥带有密码短语，填写 **Passphrase**。
   - **私钥文件（`PrivateKeyFile`）**：指定本地私钥文件路径，如有密码短语同样填写 **Passphrase**。
4. 按需配置 **提权设置**：
   - 若当前用户非 `root`，勾选启用 **`sudo`**，并根据服务器配置留空（代表服务器已配置 `NOPASSWD`）或填写 **`sudo` 密码**。
5. 保存服务器。

> [!TIP]
> 所有敏感凭据均通过 Windows DPAPI 加密后存入本地数据库，界面与接口永远不会回传明文密码。后续编辑服务器时，如果不需要修改密码或私钥，直接留空即可保留原加密凭据。

**步骤 2：一键测试连接与环境探测**
1. 在服务器列表找到刚添加的主机，点击 **测试连接 / 环境探测**。
2. 若为首次连接，系统会自动记录或提示确认服务器 SSH 公钥指纹（TOFU 校验）。
3. 探测完成后，界面会返回详细的远端体检报告：
   - **SSH 与 SFTP 通道状态**：确认命令执行与文件传输通道均畅通；
   - **系统信息**：Ubuntu 发行版名称、CPU 核数与负载、内存使用率、磁盘剩余空间；
   - **运行时与工具链**：已安装的 `.NET` 运行时版本（`dotnet --list-runtimes`）、以及 `python3`、`tar`、`systemctl`、`tmux`、`curl` 是否就绪；
   - **sudo 权限状态**：验证当前账号提权是否可用。

**步骤 3：删除服务器注意事项**
- 若某台服务器仍绑定有应用项目，系统会阻止删除并提示先迁移或删除关联项目，防止误操作导致项目失联。

![PixPin 2026 12 04 20 02 06](./images/PixPin_2026-12-04_20-02-06.png)

---

#### 4.3 应用项目配置（Projects）

录入服务器后，即可创建应用项目，定义“从本地哪个目录”同步到“服务器哪个目录”。

**步骤 1：填写基础与路径配置**
1. 进入 **应用项目（`/projects`）** 页面，点击新建项目。
2. **项目名称**：输入应用名称。
3. **所属服务器**：从下拉框选择已在 Hosts 中录入的服务器。
4. **本地发布目录（`LocalPublishDir`）**：
   - 可点击目录浏览按钮打开本地目录选择器（支持从盘符逐级浏览，并校验目录有效性及文件数量），或直接输入发布产物路径（例如 `D:\Projects\MyApi\bin\Release\net10.0\publish`）。
5. **远端工作目录（`RemoteWorkDir`）**：
   - 输入目标服务器上的部署路径（例如 `/var/www/myapi`）。

**步骤 2：绑定 systemd 服务（可选但推荐）**
- 在 **绑定服务单元（`BoundServiceUnit`）** 中选择或输入对应的 `.service` 名称（如 `myapi.service`）。
- 若绑定了服务，部署流水线会在同步前自动停止服务、同步完成后自动重启服务并检查服务存活状态。

> [!WARNING]
> 同一台服务器上的同一个 `systemd` 服务**只能绑定给一个项目**。如果该服务已被同一主机下的其他项目绑定，保存时会提示冲突拦截，避免多个项目互相覆盖。

**步骤 3：配置排除规则与清理/备份策略**
1. **排除规则（Glob 匹配）**：
   - 系统内置了常用保护规则预设（如 SQLite 数据库 `*.db`、生产配置文件如 `appsettings.Production.json`、日志目录 `logs/**` 等），你也可以自由增删自定义 Glob 规则。
   - **双重防线保护**：命中排除规则的文件，既**不会从本地上传覆盖服务器**，也不会在开启“清理远端多余文件”时**被误删**。
2. **清理远端多余文件（`CleanRemoteExtraFiles`）**：
   - 默认关闭（仅新增与覆盖，最安全）。
   - 开启后，部署时会删除远端目录中存在、但本地目录不存在（且未被排除规则保护）的多余文件。
3. **发布前备份（`BackupBeforeDeploy` & `BackupDir`）**：
   - 建议关键项目开启，并填写备份存放目录。启用后每次同步前会在服务器打包一份 `.tar.gz` 备份。

**步骤 4：配置构建、钩子、权限与健康检查**
1. **本地前置构建（可选）**：
   - 开启 **`BuildEnabled`** 后，可填写构建工作目录（`BuildWorkingDir`）和构建命令（`BuildCommand`，如 `dotnet publish -c Release -o ...`）。发布时可一键先编译再同步；若构建命令返回非零退出码，流水线会立即中止，避免把残缺产物发到线上。
2. **远端 Pre / Post Shell 钩子（可选）**：
   - `PreDeployHook`：文件同步前在远端执行的 Shell 命令。
   - `PostDeployHook`：文件同步后（启动服务前/后）在远端执行的 Shell 命令。
3. **可执行权限（`ExecutablePaths`）**：
   - 可显式指定需要在远端赋予 `chmod +x` 权限的相对路径；此外，本地扫描阶段也会自动识别 Linux ELF 可执行文件魔数并保留执行权限。
4. **健康检查（Health Check）**：
   - 填写 **`HealthCheckUrl`**（如 `http://127.0.0.1:5000/health`）和超时时间（`HealthCheckTimeoutSec`，支持 5–300 秒，默认 30 秒）。部署启动服务后，系统会依次验证 `systemd` 服务状态与 HTTP 响应探活。

![PixPin 2026 12 04 20 02 57](./images/PixPin_2026-12-04_20-02-57.png)

---

#### 4.4 差异预览与自动化部署流水线（Deploy）

配置好项目后，进入项目详情页（`/projects/:id`）执行预览与发布。

**步骤 1：执行差异预览（Diff Preview）**
1. 在项目详情页或项目卡片上，点击 **差异预览（Diff Preview）**。
2. 系统会并发扫描本地目录的 SHA-256 哈希，并向服务器发送单次扫描指令实时计算远端文件哈希。
3. 预览弹窗会清晰列出本次发布将要发生的文件变更分类：
   - **新增（Added）**
   - **修改（Modified）**
   - **删除（Deleted，仅开启清理多余文件时出现）**
   - **未变更（Unchanged，跳过传输）**
   - **受保护跳过（Skipped Protected，命中排除规则）**

> [!WARNING]
> 当项目开启了 **“清理远端多余文件”** 时，务必仔细核对 Diff 预览中的“待删除文件”清单，确认无重要数据后再放行执行。

**步骤 2：启动部署并实时观察日志终端**
1. 点击 **开始部署**，可在发布确认中按需勾选是否包含本次本地构建或清理选项。
2. 部署启动后，界面底部/侧边会打开 **实时日志终端抽屉**（通过 SignalR 实时流式推送），完整展示每个流水线阶段的执行进度与传输字节/百分比：
   - 本地前置构建（如启用）
   - 实时哈希比对与 `Tar.Gz` 压缩打包
   - 停止绑定的 `systemd` 服务 & 远端备份（如启用）
   - 执行 Pre-Deploy 钩子
   - SFTP 单包传输与远端解压（普通用户会自动先传 `/tmp` 再 `sudo tar` 解压，无需担心目录权限报错）
   - 受控清理多余文件 & `chmod +x` 权限赋予
   - 执行 Post-Deploy 钩子
   - 启动服务 & `systemd` / HTTP 双探活
3. 如遇异常卡顿或发现操作有误，可点击 **取消部署** 中止正在运行的任务。

**步骤 3：查看历史记录与诊断日志**
- 在项目详情页的 **发布历史** 列表中，可查看每一次部署的状态、变更文件明细（新增/修改/删除清单）以及完整历史日志文件。
- 若服务启动或 HTTP 探活失败，可直接点击项目关联服务的 **`journalctl` 日志** 抽屉按钮，快速定位远端报错堆栈。

![PixPin 2026 12 04 20 05 23](./images/PixPin_2026-12-04_20-05-23.png)

---

#### 4.5 远端项目文件管理（Project Files）

当需要临时查看服务器上的配置文件、检查日志文本、或微调个别远端文件而不想走完整发布流程时，可使用内置的远端文件管理器（`/projects/:id/files`）。

1. 在项目详情页点击进入 **项目文件管理**。
2. **浏览目录**：展示该项目 `RemoteWorkDir` 下的文件与子目录列表（含文件大小、修改时间、权限等）。
3. **在线查看与编辑文本文件**：
   - 点击文本或配置文件，可在编辑器中直接查看并修改内容，保存后直接写回服务器。
4. **新建、重命名与删除**：
   - 支持在当前目录新建文件或文件夹、重命名条目或删除不再需要的文件/目录。
5. **上传与下载**：
   - **上传**：支持从本地选择文件上传到指定远端目录（单文件最大支持 **100 MB**），可选择是否覆盖同名文件。
   - **下载**：支持直接下载单个文件，或将目录打包为压缩归档（`archive=true`）下载到本地。

![PixPin 2026 12 04 20 05 56](./images/PixPin_2026-12-04_20-05-56.png)

---

#### 4.6 systemd 服务管理与 tmux 一键迁移（Services）

在 **服务管理（`/services`）** 页面，你可以直接管理 Ubuntu 服务器上的 `systemd` 守护进程，或者把以前手工跑在 `tmux` 里的程序平滑迁移为正规系统服务。

**步骤 1：发现与查看服务状态**
1. 在页面顶部选择目标服务器。
2. 切换查看范围：默认聚焦 **自定义服务（`custom`）**，也可切换查看全部系统服务。
3. 列表中可直观看到每个 `.service` 的激活状态、运行子状态及开机自启状态。

**步骤 2：日常启停与 `journalctl` 实时诊断**
1. 对指定服务执行 **启动（Start）、停止（Stop）、重启（Restart）、启用自启（Enable）、禁用（Disable）** 等操作。
2. 点击 **日志（`journalctl`）** 打开右侧诊断抽屉，可指定拉取最近行数（如 200 行）或勾选 **仅看错误（Errors Only）** 快速排查故障。

> [!WARNING]
> DeployOps 内置了 **关键系统服务保护机制（ProtectedServicesGuard）**，对于核心系统级服务，执行停止、禁用或删除操作时会触发严格警告与二次确认，防止误停 SSH/网络等基础服务导致服务器失联。

**步骤 3：可视化或源码模式创建/编辑 `.service` 单元**
1. 点击新建服务（可一键加载 **ASP.NET Core 综合模板**）或点击现有服务的编辑按钮。
2. 支持 **可视化表单模式** 与 **Monaco 源码编辑器模式**（支持 `.ini` 语法高亮与行号）双向切换。
3. 保存应用前，点击 **校验配置**，系统会调用远端的 `systemd-analyze verify` 检查语法与路径问题并反馈结果。
4. 确认无误后点击保存并应用，系统会自动写入 `/etc/systemd/system/` 并重载 `daemon-reload`。
5. 如需删除不再使用的自定义服务，点击删除并按提示输入完整的单元名称（`confirmUnitName`）进行二次确认。

**步骤 4：使用 `tmux` 一键迁移向导**
如果你之前是直接登录 SSH 开个 `tmux` 跑程序，可以通过向导无缝转正为 `systemd` 服务：
1. 在服务管理页点击 **tmux 迁移向导**。
2. 系统会扫描远端服务器上的所有 `tmux` 会话与窗格，沿着 `#{pane_pid}` 向下追踪子进程树，自动提取出**真实的运行命令、工作目录（`cwd`）以及环境变量**。
3. 选中目标 `tmux` 窗格后，向导会自动将解析到的命令与路径预填到 `.service` 配置表单中，供你微调服务名、描述与运行用户。
4. 确认迁移时，可勾选 **“先终止原 tmux 进程再启动新服务”**，有效避免新旧进程争抢同一个监听端口导致启动失败。

![PixPin 2026 12 04 20 06 15](./images/PixPin_2026-12-04_20-06-15.png)

---

#### 4.7 Nginx 配置与站点管理（Nginx）

在 **Nginx 管理（`/nginx`）** 页面，无需手敲繁琐的 SSH 命令即可完成反向代理与站点配置全生命周期管理。

**步骤 1：检查环境与一键安装**
1. 选择目标服务器，查看 Nginx 概览卡片：包括是否已安装、版本号、服务运行状态（主进程 PID 与 Worker 数量）以及当前配置文件语法校验状态（`nginx -t`）。
2. 若服务器尚未安装 Nginx 且系统具备 `apt`，可直接点击界面上的 **安装 Nginx** 按钮自动完成安装。

**步骤 2：创建或编辑站点配置文件**
1. 在左侧文件树中浏览 `/etc/nginx/` 下的配置文件（按主配置 `nginx.conf`、站点配置 `sites-available/` / `conf.d/`、代码片段 `snippets/`、参数文件 `proxy_params` 等分类展示）。
2. 点击 **新建文件** 时，可直接选用内置实用模板快速生成配置（自动使用 Linux `LF` 换行符）：
   - 空白配置（`blank`）
   - 通用反向代理（`reverse-proxy`）
   - ASP.NET Core 反向代理（`aspnet-proxy`，内置 WebSocket `Upgrade` 转发头）
   - 前端静态 SPA（`static-spa`，内置 `try_files $uri $uri/ /index.html;`）
   - HTTPS 反向代理（`https-proxy`，预置 Let's Encrypt 证书路径模板）
   - 常用 Snippet 片段（`snippet-proxy-headers`、`snippet-security-headers`）
3. 在 Monaco 编辑器中修改配置后点击保存；系统支持在应用前自动执行 **`nginx -t`** 验证语法，如果配置有误会精确高亮或定位到报错行号，防止错误配置搞挂线上站点。

**步骤 3：启用/禁用站点、配置备份与回滚**
- **站点开关**：在 `sites-available` 中的站点配置文件上，一键切换启用/禁用状态（自动维护 `sites-enabled` 软链接）。
- **备份与恢复**：每次修改配置文件都会保留备份历史，可在 **历史备份** 弹窗中对比内容并一键恢复指定版本。
- **服务控制与全量导出**：支持执行 `reload` / `restart` / `start` / `stop` 等服务动作、`nginx -T` 全量配置查看、以及删除非受保护配置文件（需输入相对路径二次确认，`nginx.conf` 与核心 `params` 文件受保护防误删）。

**步骤 4：查看 Nginx 运行日志**
- 点击 **查看日志**，选择 `error.log` 或 `access.log` 等日志文件并设定拉取行数，即可快速诊断 502/404 或反代异常问题。

![PixPin 2026 12 04 20 08 14](./images/PixPin_2026-12-04_20-08-14.png)

---

#### 4.8 Certbot HTTPS 证书管理（Certbot）

在 **Certbot（`/certbot`）** 页面，你可以为已配置 Nginx 域名的站点快速申请、安装和续期免费的 Let's Encrypt HTTPS 证书。

**步骤 1：安装 Certbot**
1. 选择目标服务器，系统会自动检测 Certbot 及 Nginx 插件是否就绪。
2. 若未安装，按照页面的分步引导点击 **安装 Certbot** 完成环境部署。

**步骤 2：申请或更新 SSL 证书**
1. 点击 **申请/更新证书**，系统会自动从当前 Nginx 配置的 `server_name` 中提取可用域名供快速选择（自动过滤 `localhost`、IP、通配符等无效项）。
2. 填写有效域名（如 `api.example.com`）与管理员邮箱（用于接收证书到期提醒）。
3. 提交后执行签发流程，成功后证书列表会显示证书名称、密钥类型（如 ECDSA/RSA）、包含域名、剩余有效天数及证书/私钥路径。

> [!TIP]
> 申请 Let's Encrypt 证书前，请确保域名的 DNS A/AAAA 记录已正确解析到该服务器公网 IP，且服务器防火墙已放行 `80`（及 `443`）端口。

**步骤 3：将证书安装至 Nginx 并开启自动续期**
1. 在证书列表中点击 **安装到 Nginx**，将已签发的证书绑定至对应的 Nginx 站点配置。
2. 在自动续期区域开启并配置 **自动续期定时任务（Auto-Renew）**，同时可随时点击 **手动续期（Renew）** 测试或刷新即将过期的证书。
3. 若需下线某域名证书，可执行删除操作（需输入证书名称二次确认，支持勾选删除前吊销 `Revoke`）。

![PixPin 2026 12 04 20 08 45](./images/PixPin_2026-12-04_20-08-45.png)
---

### 5. 进阶技巧与最佳实践

1. **善用 Glob 排除规则保护线上数据**
   - 如果远端运行目录中存放了 SQLite 数据库文件（`*.db`）、用户上传文件目录（`uploads/**`）或服务器独立的生产配置文件（`**/appsettings.Production.json`），请务必确保它们在项目的排除规则列表中。这样即使开启了“清理远端多余文件”，这些文件也会受到双重保护，绝不会被覆盖或删除。
2. **优先使用非 `root` 账号 + `sudo` 或独立目录权限**
   - 生产环境建议在 Ubuntu 上创建专门的部署用户（如 `deploy`），并将 `/var/www/<app>` 的所有权赋给该用户；若需要操作 `systemd`/`nginx`/`certbot`，再为其配置 `sudo`。
3. **配合本地构建 + HTTP 探活构建可靠发布闭环**
   - 为你的 ASP.NET Core 服务增加一个轻量的健康检查接口（如 `/health` 返回 `200 OK`），并在 DeployOps 项目配置中填入 `HealthCheckUrl`。这样每次发布后不仅能确认进程活着，还能确认应用真正完成了初始化并能正常响应 HTTP 请求。
4. **在测试环境先用 `docker/test-ubuntu` 演练**
   - 遇到复杂的前后置 Shell 钩子或清理策略时，可先用本地 Docker Ubuntu 容器跑一遍 Diff 预览与完整发布，确认无误再切到正式服务器。
5. **快速打开桌面程序运行日志**
   - 如果桌面端自身出现界面或底层通信异常，可在页面中打开“程序运行日志”面板或直接前往 `%LocalAppData%\DeployOps\app-logs\` 查看当天的 `deployops-YYYYMMDD.log`。

---

### 6. 常见问题排查（FAQ）

#### Q1：测试连接时提示“主机公钥指纹发生变更”怎么办？
- **原因**：DeployOps 采用 TOFU 安全机制。当目标服务器重装了系统、更换了 SSH 密钥，或者同一个 IP 指向了另一台机器时，公钥 SHA-256 指纹会发生变化，系统会主动拦截以防中间人攻击。
- **解决方法**：先核实是否确实是你主动重装或变更了服务器；确认安全后，在界面提示中点击信任/更新新的服务器指纹即可恢复连接。

#### Q2：配置了普通用户 `sudo`，但执行部署或管理服务时提示需要密码或提权失败？
- **原因**：服务器未给该用户配置 `NOPASSWD`，且 DeployOps 主机配置中未填写 `sudo` 密码（或密码填写错误）。
- **解决方法**：编辑该主机资产，确认已开启 `UseSudo` 并填入正确的 `sudo` 密码；或者在远端 Ubuntu 的 `/etc/sudoers.d/` 中为该用户配置免密 sudo 权限。

#### Q3：部署时卡在或报错在本地前置构建阶段？
- **原因**：构建命令（如 `dotnet publish ...`）返回了非零退出码，流水线按安全策略自动熔断，不会继续覆盖远端文件。
- **解决方法**：展开实时部署日志抽屉查看具体的编译错误；检查本地机器是否安装了对应的 `.NET SDK` 版本，以及 `BuildWorkingDir`（构建工作目录）是否指向包含 `.csproj` 或 `.sln` 的正确目录。

#### Q4：保存项目时提示 `SERVICE_ALREADY_BOUND`（服务已被其他项目绑定）？
- **原因**：为防止多项目互相覆盖和误启停，DeployOps 禁止同一台服务器上的同一个 `systemd` 服务单元同时被两个项目绑定。
- **解决方法**：检查同一主机下的其他项目，确认是否选错了服务名；如确实需要更换归属项目，请先解除原项目的服务绑定。

#### Q5：编辑 Nginx 配置后保存失败，并提示某行存在语法错误？
- **原因**：DeployOps 在保存或应用配置前调用了远端 `nginx -t` 校验，发现配置语法不合法并阻止了生效。
- **解决方法**：根据编辑器定位的错误行号和 `nginx -t` 返回的报错详情（如缺少分号 `;`、未知指令或引用路径不存在）修改后再保存。

#### Q6：在 Windows PowerShell 中运行 `scripts` 或 `npm` 命令报权限拦截错误？
- **原因**：本地 Windows 的 PowerShell 执行策略禁止运行未签名的 `.ps1` 脚本（如 `npm.ps1`）。
- **解决方法**：改用命令提示符（CMD），或在 PowerShell 中显式使用 `npm.cmd` 以及仓库提供的 `scripts\package.cmd` / `scripts\dev.cmd` / `scripts\dev-desktop.cmd`。

#### Q7：如何获取完整的程序诊断日志反馈问题？
- **解决方法**：DeployOps 使用 Serilog 自动将程序运行日志按天写入 `%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`（默认保留 5 天）。你也可以通过界面中的程序日志入口一键打开该日志目录获取对应日志文件。