<div align="center">

# DeployOps — 轻量级远端部署与服务管理系统

**A self-hosted incremental deployment and Linux server management platform (WPF + WebView2 Desktop & ASP.NET Core + React)**

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-10.0-512BD4?logo=dotnet&logoColor=white)](https://learn.microsoft.com/aspnet/core/)
[![WPF + WebView2](https://img.shields.io/badge/Desktop-WPF%20%2B%20WebView2-0078D4?logo=windows&logoColor=white)](https://learn.microsoft.com/microsoft-edge/webview2/)
[![React](https://img.shields.io/badge/React-19.2-61DAFB?logo=react&logoColor=black)](https://react.dev/)
[![TypeScript](https://img.shields.io/badge/TypeScript-5.9-3178C6?logo=typescript&logoColor=white)](https://www.typescriptlang.org/)
[![Vite](https://img.shields.io/badge/Vite-7.3-646CFF?logo=vite&logoColor=white)](https://vite.dev/)
[![Tailwind CSS](https://img.shields.io/badge/Tailwind%20CSS-4.1-06B6D4?logo=tailwindcss&logoColor=white)](https://tailwindcss.com/)
[![SQLite](https://img.shields.io/badge/SQLite-EF%20Core%2010-003B57?logo=sqlite&logoColor=white)](https://www.sqlite.org/)

[English Overview](#english) · [完整中文文档](#chinese)

</div>

<!-- GITHUB_HELPER_DOCS_NAV_START -->
## 📚 项目文档导航

- **[用户使用手册](./docs/USER_GUIDE.md)** — 面向最终用户的安装准备、功能操作步骤指南与常见问题 FAQ
- **[详细技术文档](./docs/TECHNICAL.md)** — 系统架构、核心模块设计、数据模型、接口契约与部署排错指南
- **[AI 项目概述 (AGENTS.md)](./AGENTS.md)** — 面向后续 AI 编程助手的结构化项目概述、代码地图、开发约定与构建测试指令
<!-- GITHUB_HELPER_DOCS_NAV_END -->

---

<a id="english"></a>

## 🌐 English Overview

> Looking for full documentation in Simplified Chinese? **[跳转到完整中文文档 ↓](#chinese)**

**DeployOps** is a lightweight, self-hosted remote deployment and server governance tool built for shipping artifacts from a local Windows environment (such as ASP.NET Core builds) to remote Ubuntu Linux servers. It ships as a native **WPF + Microsoft Edge WebView2 desktop shell (`DeployOps.exe`)** with an embedded **ASP.NET Core 10** backend and a **React 19 + TypeScript** workbench.

### ✨ Key Features

- **Native Desktop Shell + Web Workbench**: `DeployOps.Desktop` hosts `DeployOps.Server` in-process on an available local loopback port and shuts down gracefully on exit.
- **Secure Asset & Live Host Monitoring**: Supports SSH password, private key text/file (with passphrase), and `sudo -S` password injection. Credentials are encrypted via Windows DPAPI and stored in local SQLite, with TOFU host-key fingerprint verification, environment probing, and real-time host metrics.
- **Real-Time Incremental Sync (`ISyncEngine`)**: Pure .NET parallel local SHA-256 hashing (including ELF executable detection), single-pass remote `python3`/`sha256sum` scanning, single `Tar.Gz` SFTP streaming with progress, and Glob-based protection rules (`DotNet.Glob`) for SQLite databases, production configs, and logs.
- **Automated Deployment Pipeline**: Optional local `dotnet publish` build, Pre/Post remote hooks, service stop & on-demand `.tar.gz` backup, incremental sync & controlled cleanup, `chmod +x`, service start, systemd/HTTP health checks, plus a SignalR live terminal and `journalctl` diagnostic drawer.
- **Remote Project Files, systemd & tmux Governance**: Browse and edit remote project files in Monaco Editor; manage systemd units with critical-service safeguards and `systemd-analyze verify`; migrate running `tmux` workloads to systemd by inspecting `#{pane_pid}` process trees.
- **Nginx & Certbot Operations**: Manage Nginx site configs, toggles, backups/restores, log tails, and full dumps; install Certbot and issue, install, renew, or delete SSL/TLS certificates step by step.
- **Structured App Diagnostics**: Serilog writes simultaneously to console, an in-app live log viewer, and daily rolling log files (`%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`).

### 🛠️ Tech Stack

| Layer | Technologies |
| :--- | :--- |
| **Desktop Shell** | .NET 10 (`net10.0-windows`), WPF, Microsoft Edge WebView2 |
| **Backend Server** | ASP.NET Core 10, SignalR, EF Core SQLite, Serilog, SSH.NET, DotNet.Glob |
| **Frontend Web** | React 19, TypeScript 5.9, Vite 7, Tailwind CSS 4, TanStack Query, Zustand, React Router 7, Monaco Editor, Lucide React |
| **Testing** | xUnit, `Microsoft.AspNetCore.Mvc.Testing`, Coverlet, Ubuntu 24.04 Docker SSH target |

### 🚀 Quick Start (Windows)

> **PowerShell Note**: If execution policy blocks `npm.ps1`, use `npm.cmd` or the repository's `.cmd` scripts.

```cmd
:: 1. Package the standalone desktop app into dist\DeployOps\DeployOps.exe
scripts\package.cmd

:: 2. Run the packaged desktop application
dist\DeployOps\DeployOps.exe

:: 3. Or run in hot-reload development mode:
scripts\dev-desktop.cmd   :: WPF WebView2 + Vite (http://127.0.0.1:5173)
scripts\dev.cmd           :: Browser mode (Server :5080 + Vite :5173)

:: 4. Run automated tests
dotnet test DeployOps.sln
```

Optional Docker Ubuntu test server (`root`/`rootpass`, `deploy`/`deploypass`):

```cmd
docker build -t deployops-test-ubuntu docker/test-ubuntu
docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
```

---

<a id="chinese"></a>

## 🇨🇳 完整中文文档

> Need a quick summary in English? **[Back to English Overview ↑](#english)**

### 📑 目录导航

- [项目简介](#项目简介)
- [核心特性](#核心特性)
- [技术栈](#技术栈)
- [项目目录结构](#项目目录结构)
- [环境要求与快速开始](#环境要求与快速开始)
  - [一键打包发布桌面端](#一键打包发布桌面端)
  - [开发模式联调](#开发模式联调)
  - [前端独立构建与单元测试](#前端独立构建与单元测试)
  - [Docker Ubuntu 测试容器（可选）](#docker-ubuntu-测试容器可选)
- [日志与本地存储](#日志与本地存储)

---

### 项目简介

**DeployOps** 是专为本地 Windows 开发环境（如 ASP.NET Core 编译产物）到远端 Ubuntu Linux 服务器打造的轻量级自托管增量部署与服务管理平台。

项目提供基于 **WPF + Microsoft Edge WebView2** 的原生桌面外壳（`DeployOps.exe`），进程内自动托管 **ASP.NET Core 10** 后端与 **React 19** 现代管理界面，双击即可启动完整桌面工作台，也支持在开发阶段通过浏览器联调运行。

---

### 核心特性

- **原生桌面外壳 + Web 工作台**
  - `DeployOps.Desktop` 基于 WPF 与 WebView2 封装，启动时在进程内自动托管 `DeployOps.Server`，自动探测可用的本地回环端口，并在退出时优雅停机释放资源。
- **安全资产管理与主机实时监控**
  - 支持 SSH 密码、私钥文本/私钥文件（含 Passphrase）以及 `sudo -S` 密码注入。
  - 敏感凭据通过 Windows DPAPI 加密后存储于本地 SQLite 数据库。
  - 支持 TOFU 主机公钥指纹校验、一键环境探测以及远端主机实时监控指标采集（`/api/hosts/{id}/metrics`）。
- **实时增量同步引擎 (`ISyncEngine`)**
  - 纯 `.NET` 并行计算本地文件 SHA-256 哈希（含 ELF 可执行文件魔数识别）。
  - 远端单次执行 `python3` / `sha256sum` 实时剪枝扫描，并与本地差异对比生成增量同步计划。
  - 通过 `Tar.Gz` 单包 SFTP 流式传输并实时汇报上传进度。
  - 基于 `DotNet.Glob` 内置 SQLite、生产环境配置及日志文件的保护规则，在上传与清理阶段提供双重防线。
- **自动化部署流水线**
  - 支持可选的本地 `dotnet publish` 前置构建、Pre/Post 远端命令钩子、停服及按需 `.tar.gz` 备份、增量同步与受控清理、自动 `chmod +x` 赋权、启服与 systemd/HTTP 双重健康探活。
  - 配备 VS Code 风格的 SignalR 实时部署日志终端（`DeployLogHub`）与 `journalctl` 服务诊断抽屉。
- **远端项目文件在线管理**
  - 支持浏览远端项目目录结构，并通过内置 Monaco Editor 直接查看和编辑远端文件，同时支持本地目录选择器配置本地发布目录。
- **systemd 与 tmux 治理**
  - 支持用户自定义服务与全部系统服务发现，关键系统服务提供防误停二次确认保护（`ProtectedServicesGuard`）。
  - 提供可视化配置表单与 Monaco 源码编辑器，支持 `systemd-analyze verify` 语法校验。
  - 内置 `tmux` 一键迁移向导，可沿 `#{pane_pid}` 子进程树解析真实运行中的应用命令并迁移托管为 systemd 服务。
- **Nginx 与 Certbot 运维管理**
  - **Nginx 管理**：支持配置文件查看、新建、重命名、删除、站点启用/禁用切换、完整配置转储（`nginx -T`）、配置语法测试、历史备份查看与回滚、日志尾部查看、服务控制以及一键安装 Nginx。
  - **Certbot 管理**：支持分步安装 Certbot，以及 SSL/TLS 证书的签发/更新、安装部署、续期、吊销删除与自动续期配置。
- **Serilog 结构化应用日志**
  - 后端与桌面外壳统一使用 Serilog 记录运行日志，同步输出到控制台、界面内置实时“程序运行日志”终端以及按天滚动的本地日志文件。

---

### 技术栈

| 模块 | 核心技术与依赖 |
| :--- | :--- |
| **桌面外壳 (`DeployOps.Desktop`)** | `.NET 10` (`net10.0-windows`)、WPF、Microsoft Edge WebView2 (`1.0.4314.35`) |
| **服务端 (`DeployOps.Server`)** | ASP.NET Core 10、SignalR、Entity Framework Core SQLite (`10.*`)、SSH.NET (`2026.0.1`)、DotNet.Glob (`3.1.3`)、Serilog (`Serilog.AspNetCore` / `Console` / `File`) |
| **前端工作台 (`DeployOps.Web`)** | React 19.2、TypeScript 5.9、Vite 7.3、Tailwind CSS 4.1、TanStack Query v5、React Router v7、Zustand v5、`@microsoft/signalr`、`@monaco-editor/react`、`lucide-react` |
| **自动化测试 (`DeployOps.Tests`)** | `.NET 10`、xUnit (`2.9.3`)、`Microsoft.AspNetCore.Mvc.Testing`、Coverlet |
| **测试目标环境** | Docker Ubuntu 24.04（内置 `openssh-server`、`python3`、`tmux`、`curl`、`sudo`） |

---

### 项目目录结构

```text
.
├── DeployOps.sln                         # Visual Studio / .NET 解决方案
├── DeployOps.iss                         # Inno Setup 安装包配置脚本
├── global.json                           # .NET SDK 版本配置
├── docker/
│   └── test-ubuntu/
│       └── Dockerfile                    # Ubuntu 24.04 SSH 集成测试容器定义
├── scripts/
│   ├── dev.cmd                           # 纯浏览器开发联调脚本（Server :5080 + Vite :5173）
│   ├── dev-desktop.cmd                   # WPF 桌面外壳 + Vite 热更新联调脚本
│   └── package.cmd                       # 一键构建前后端并打包生成 dist\DeployOps\
├── src/
│   ├── FrontendPublish.targets           # MSBuild 前端自动构建与静态资源发布目标
│   ├── DeployOps.Desktop/                # WPF + WebView2 原生桌面外壳
│   ├── DeployOps.Server/                 # ASP.NET Core 后端服务
│   │   ├── Controllers/                  # REST API（Hosts, Projects, Deployments, ProjectFiles, Systemd, Tmux, Nginx, Certbot, FileSystem, AppLogs）
│   │   ├── Data/                         # EF Core SQLite 上下文与实体模型
│   │   ├── Hosting/                      # 内嵌服务宿主与端口探测（DeployOpsServerHost）
│   │   ├── Hubs/                         # SignalR 实时日志集线器（DeployLogHub）
│   │   ├── Logging/                      # Serilog 初始化与内存实时日志流
│   │   ├── Models/                       # 请求/响应 DTO 定义
│   │   ├── Security/                     # 凭据保护（DPAPI）、异常与 POSIX Shell 转义
│   │   └── Services/                     # 核心业务服务（Ssh, Sync, Pipeline, ProjectFiles, Systemd, Tmux, Nginx, Certbot）
│   └── DeployOps.Web/                    # React + TypeScript + Vite 前端工程
│       └── src/
│           ├── api/                      # REST 客户端、SignalR 连接与类型定义
│           ├── components/               # 布局、Monaco 编辑器、日志抽屉、模态框等组件
│           ├── pages/                    # 仪表盘、主机、项目、项目文件、服务、Nginx、Certbot 页面
│           └── stores/                   # Zustand 状态管理
└── tests/
    └── DeployOps.Tests/                  # xUnit 单元测试与 WebApplicationFactory 集成测试
```

---

### 环境要求与快速开始

- **运行与开发环境**：Windows（桌面端目标框架为 `net10.0-windows`）、.NET 10 SDK、Node.js & npm、Microsoft Edge WebView2 Runtime。
- **远端目标服务器**：Ubuntu / Linux（需开启 SSH 服务；若使用高效远端增量扫描，推荐目标机安装 `python3` 或具备 `sha256sum`）。

> **Windows PowerShell 提示**：若系统执行策略拦截 `npm.ps1`，请统一使用 `npm.cmd` 或仓库 `scripts\` 目录下的 `.cmd` 脚本。

#### 一键打包发布桌面端

在仓库根目录执行：

```cmd
scripts\package.cmd
```

打包完成后会在 `dist\DeployOps\` 生成完整的桌面运行目录，直接双击或命令行运行即可启动：

```cmd
dist\DeployOps\DeployOps.exe
```

#### 开发模式联调

- **桌面壳热更新联调**（启动后端与 Vite，并将 WPF WebView2 指向 `http://127.0.0.1:5173`）：
  ```cmd
  scripts\dev-desktop.cmd
  ```
- **纯浏览器开发联调**（后端监听 `5080`，Vite 监听 `5173` 并代理 `/api` 与 `/hubs`）：
  ```cmd
  scripts\dev.cmd
  ```

#### 前端独立构建与单元测试

- **前端依赖安装与构建**（位于 `src\DeployOps.Web`）：
  ```cmd
  cd src\DeployOps.Web
  npm.cmd install
  npm.cmd run build
  ```
- **运行后端与核心引擎测试**：
  ```cmd
  dotnet test DeployOps.sln
  ```

#### Docker Ubuntu 测试容器（可选）

仓库提供用于本地模拟远端 Ubuntu 服务器的 Docker 配置（`docker/test-ubuntu/Dockerfile`），默认开放 `22` 与 `5000` 端口：

```cmd
docker build -t deployops-test-ubuntu docker/test-ubuntu
docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
```

内置测试账号：
- `root` / `rootpass`
- 普通提权用户：`deploy` / `deploypass`

---

### 日志与本地存储

- **本地数据库**：主机连接资产（凭据经 Windows DPAPI 加密）、项目配置与部署变更记录保存在本地 SQLite 数据库中。
- **应用运行日志**：Serilog 按天滚动写入 `%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`，默认保留 5 天，可在应用内“程序运行日志”面板实时查看或直接打开日志目录。