# DeployOps — 轻量级远端部署与服务管理系统

专为本地 Windows 开发环境（ASP.NET Core 编译产物）到远端 Ubuntu Linux 服务器的自托管增量部署与 systemd 服务管理平台。提供 **WPF + WebView2 原生桌面外壳（`DeployOps.exe`）** 内嵌 ASP.NET Core 后端，双击即可启动完整桌面应用。

## 核心能力
- **原生桌面外壳 + Web 工作台**：`DeployOps.Desktop` 基于 WPF + Microsoft Edge WebView2 封装，启动后在进程内自动托管 `DeployOps.Server`（自动探测可用本地回环端口并优雅停机释放）。
- **Serilog 结构化日志**：后端与桌面外壳统一采用 Serilog 记录日志，同时输出控制台、实时“程序运行日志”终端以及按天滚动日志文件（`%LocalAppData%\DeployOps\app-logs\deployops-YYYYMMDD.log`，默认保留 5 天）。
- **安全资产管理**：支持 SSH 密码、私钥文本/文件（含 Passphrase）与 `sudo -S` 密码注入；凭据通过 Windows DPAPI 加密存入本地 SQLite；支持 TOFU 主机公钥指纹校验与一键环境探测。
- **实时增量同步 (`ISyncEngine`)**：纯 `.NET` 并行计算本地 SHA-256（含 ELF 可执行魔数识别）+ 远端单次 `python3`/`sha256sum` 实时剪枝扫描 + `Tar.Gz` 单包 SFTP 进度传输；内置 SQLite/生产配置/日志 Glob 保护规则（上传与清理双重防线）。
- **自动化部署流水线**：支持可选本地 `dotnet publish` 前置构建、Pre/Post 远端钩子、停服与按需 `.tar.gz` 备份、增量同步与受控清理、`chmod +x`、启服与 systemd/HTTP 双探活，配备 VS Code 风格 SignalR 实时终端与 `journalctl` 诊断抽屉。
- **systemd 与 tmux 治理**：支持用户自定义服务与全部系统服务发现、关键系统服务防误停二次确认、可视化配置与 Monaco 源码编辑器、`systemd-analyze verify` 校验，以及沿 `#{pane_pid}` 子进程树解析真实应用的 `tmux` 一键迁移向导。

## 运行与打包

> **Windows PowerShell 提示**：若系统策略拦截 `npm.ps1`，请统一使用 `npm.cmd` 或仓库提供的 `.cmd` 脚本。

### 一键打包发布桌面端 (`DeployOps.exe`)
```cmd
scripts\package.cmd
```
打包完成后会在 `dist\DeployOps\` 生成完整的桌面运行目录，直接双击或运行：
```cmd
dist\DeployOps\DeployOps.exe
```

### 开发模式联调
- **桌面壳热更新联调**（Vite + WPF WebView2 指向 `http://127.0.0.1:5173`）：
  ```cmd
  scripts\dev-desktop.cmd
  ```
- **纯浏览器开发联调**（后端 `5080` + Vite `5173`）：
  ```cmd
  scripts\dev.cmd
  ```

## Docker Ubuntu 测试容器（可选）
```cmd
docker build -t deployops-test-ubuntu docker/test-ubuntu
docker run -d --name deployops-ubuntu -p 2222:22 -p 15000:5000 deployops-test-ubuntu
```
测试账号：`root` / `rootpass` 或普通提权用户 `deploy` / `deploypass`。
