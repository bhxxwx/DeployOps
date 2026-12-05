using System.Text;
using System.Text.RegularExpressions;
using DeployOps.Server.Models;
using DeployOps.Server.Security;

namespace DeployOps.Server.Services.Systemd;

public static partial class ServiceUnitParser
{
    public const string DefaultEnvMergeComment = "# 以下为从 tmux 进程提取的环境变量，请核对后保留";

    public static readonly IReadOnlyList<SystemdTemplatePlaceholderDto> TemplatePlaceholders =
    [
        new("{{unitName}}", "服务 Unit 名", "完整服务文件名（自动补齐 .service）", "myapp.service"),
        new("{{shortName}}", "服务短名", "去掉 .service 后缀的名称，常用于日志标识和默认路径", "myapp"),
        new("{{description}}", "服务描述", "[Unit] Description 描述文本", "ASP.NET Core Service (myapp)"),
        new("{{workingDirectory}}", "工作目录", "应用部署根目录 WorkingDirectory", "/var/www/myapp"),
        new("{{execStart}}", "启动命令", "进程启动命令 ExecStart", "/usr/bin/dotnet /var/www/myapp/myapp.dll"),
        new("{{user}}", "运行用户", "服务运行 Linux 用户名 User", "www-data"),
        new("{{group}}", "运行用户组", "服务运行用户组 Group（默认同 User）", "www-data"),
        new("{{exampleNonRootUser}}", "非 root 示例用户", "当 User 为 root 时回退为服务短名，否则等于 User", "www-data"),
    ];

    public static readonly string DefaultAspNetTemplateSource = PosixShellEscaper.NormalizeToLf(
        """
        [Unit]
        Description={{description}}
        After=network-online.target
        Wants=network-online.target

        # 防止崩溃循环：60秒内最多启动5次，超出则进入failed状态等待人工介入
        # 注意：StartLimit* 必须写在 [Unit] 段，写在 [Service] 段在新版 systemd 中不生效
        StartLimitIntervalSec=60
        StartLimitBurst=5

        [Service]
        # 启动类型：exec 会等待 ExecStart 真正执行成功，比 simple 更严格
        Type=exec

        # 运行身份：强烈建议使用专用非 root 用户（需提前创建）
        # sudo useradd --system --shell /usr/sbin/nologin --home-dir {{workingDirectory}} {{exampleNonRootUser}}
        # 若该用户没有同名用户组，可修改或删除下方 Group 行（不写时 systemd 自动使用其主用户组）
        User={{user}}
        Group={{group}}

        WorkingDirectory={{workingDirectory}}
        ExecStart={{execStart}}

        # 重启策略：生产环境推荐 on-failure，仅异常退出时重启
        # 若业务要求任何退出都必须拉起，可改为 always，但需知晓其调试时的副作用
        Restart=on-failure
        RestartSec=10

        # 停止信号：.NET 的优雅关闭监听的是 SIGTERM，而非 SIGINT
        KillSignal=SIGTERM
        TimeoutStopSec=90

        # 环境变量：仅保留 ASP.NET Core 运行所需，避免残留交互式 shell 变量
        Environment=ASPNETCORE_ENVIRONMENT=Production
        Environment=ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
        Environment=DOTNET_NOLOGO=true

        # 资源限制：MemoryMax 为硬上限，超出会被 OOM 杀掉，请根据实际负载调整
        # 可叠加 MemoryHigh=400M 作为软限制，触发更早的内存回收
        MemoryMax=800M
        LimitNOFILE=65535

        # 安全沙箱（默认全部注释，避免与 /home、/root 路径或现有写权限冲突，请按需取消注释并测试验证）：
        #
        # [禁止提权] 阻止进程及其子进程通过 setuid/setgid/capabilities 获取新权限
        # 影响：若程序内部需要调用 sudo 或提权工具会失败；一般 Web 服务无副作用，推荐优先开启
        # NoNewPrivileges=true
        #
        # [独立临时目录] 为服务分配私有的 /tmp 和 /var/tmp，与宿主机其他进程隔离
        # 影响：若需通过 /tmp 与宿主机其他进程共享文件或 Unix Socket 将无法互通
        # PrivateTmp=true
        #
        # [文件系统只读保护] strict 会将整个文件系统挂载为只读，仅下方 ReadWritePaths 指定的目录可写
        # 影响：开启后必须同时配置 ReadWritePaths，否则写日志、SQLite、上传文件等会报 Read-only file system
        # ProtectSystem=strict
        #
        # [家目录隔离] true 会使 /home、/root、/run/user 完全不可见（可改为 read-only 仅允许只读）
        # 影响：若 WorkingDirectory 或 ExecStart 位于 /home 或 /root 下，设为 true 会导致启动失败 (200/CHDIR)
        #       此时切勿设为 true，应保持注释或改为 ProtectHome=read-only 并配合 ReadWritePaths
        # ProtectHome=true
        #
        # [可写目录白名单] 配合 ProtectSystem=strict 使用，声明服务允许写入的路径（空格分隔或写多行）
        # 影响：需覆盖应用工作目录、日志目录和数据目录；未列出的路径均不可写
        # ReadWritePaths={{workingDirectory}}
        # 如果应用需要写日志或数据到其他目录，继续追加 ReadWritePaths：
        # ReadWritePaths=/var/log/{{shortName}} /var/lib/{{shortName}}

        # 可选进阶加固（建议在测试环境逐项验证后再启用）：
        #
        # [禁止加载内核模块] 阻止服务加载/卸载 Linux 内核模块；影响：普通业务服务无影响
        # ProtectKernelModules=true
        #
        # [保护 cgroups] 将 /sys/fs/cgroup 挂载为只读；影响：容器管理或需修改 cgroup 的监控工具会受限
        # ProtectControlGroups=true
        #
        # [禁止 SUID/SGID] 禁止创建带 SUID/SGID 权限位的文件；影响：普通业务服务无影响
        # RestrictSUIDSGID=true
        #
        # [限制网络协议族] 仅允许本机 Socket 与 IPv4/IPv6 网络通信；影响：使用 Netlink/原始套接字等底层协议的程序会失败
        # RestrictAddressFamilies=AF_UNIX AF_INET AF_INET6
        #
        # [禁用 Core Dump] 崩溃时不生成 core 转储文件，防止敏感内存数据落盘；影响：无法用 core 文件事后调试崩溃
        # LimitCORE=0

        # 日志标识：便于 journalctl -t {{shortName}} 精确过滤
        SyslogIdentifier={{shortName}}

        [Install]
        WantedBy=multi-user.target
        """);

    [GeneratedRegex(@"\{\{(unitName|shortName|description|workingDirectory|execStart|user|group|exampleNonRootUser)\}\}", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex TemplatePlaceholderRegex();

    [GeneratedRegex(@"^(\s*#\s*ReadWritePaths\s*=)(.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CommentedReadWritePathsRegex();
    public static SystemdUnitModelDto Parse(string unitName, string rawContent)
    {
        var normalized = PosixShellEscaper.NormalizeToLf(rawContent);
        var section = string.Empty;

        var description = string.Empty;
        var after = "network.target";
        var wants = string.Empty;
        var serviceType = "simple";
        var workingDirectory = string.Empty;
        var execStart = string.Empty;
        var restart = "always";
        var restartSec = 5;
        var user = string.Empty;
        string? group = null;
        var envList = new List<EnvVarPairDto>();
        var wantedBy = "multi-user.target";

        var extraUnit = new List<string>();
        var extraService = new List<string>();
        var extraInstall = new List<string>();

        var hasExplicitAfter = false;
        var hasExplicitRestart = false;
        var hasExplicitWantedBy = false;

        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = line[..eqIdx].Trim();
            var value = line[(eqIdx + 1)..].Trim();

            switch (section)
            {
                case "unit":
                    if (key.Equals("Description", StringComparison.OrdinalIgnoreCase)) description = value;
                    else if (key.Equals("After", StringComparison.OrdinalIgnoreCase)) { after = value; hasExplicitAfter = true; }
                    else if (key.Equals("Wants", StringComparison.OrdinalIgnoreCase)) wants = value;
                    else extraUnit.Add($"{key}={value}");
                    break;

                case "service":
                    if (key.Equals("Type", StringComparison.OrdinalIgnoreCase)) serviceType = value;
                    else if (key.Equals("WorkingDirectory", StringComparison.OrdinalIgnoreCase)) workingDirectory = value;
                    else if (key.Equals("ExecStart", StringComparison.OrdinalIgnoreCase)) execStart = value;
                    else if (key.Equals("Restart", StringComparison.OrdinalIgnoreCase)) { restart = value; hasExplicitRestart = true; }
                    else if (key.Equals("RestartSec", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var sec)) restartSec = sec;
                    else if (key.Equals("User", StringComparison.OrdinalIgnoreCase)) user = value;
                    else if (key.Equals("Group", StringComparison.OrdinalIgnoreCase)) group = value;
                    else if (key.Equals("Environment", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var pair in ParseEnvironmentLine(value))
                        {
                            envList.Add(pair);
                        }
                    }
                    else extraService.Add($"{key}={value}");
                    break;

                case "install":
                    if (key.Equals("WantedBy", StringComparison.OrdinalIgnoreCase)) { wantedBy = value; hasExplicitWantedBy = true; }
                    else extraInstall.Add($"{key}={value}");
                    break;
            }
        }

        return new SystemdUnitModelDto(
            PosixShellEscaper.ValidateUnitName(unitName),
            description,
            hasExplicitAfter ? after : "network.target",
            wants,
            serviceType,
            workingDirectory,
            execStart,
            hasExplicitRestart ? restart : "always",
            restartSec,
            user,
            group,
            envList,
            hasExplicitWantedBy ? wantedBy : "multi-user.target",
            extraUnit,
            extraService,
            extraInstall);
    }

    public static string Render(SystemdUnitModelDto model)
    {
        var sb = new StringBuilder();
        sb.Append("[Unit]\n");
        if (!string.IsNullOrWhiteSpace(model.Description))
            sb.Append("Description=").Append(model.Description.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.After))
            sb.Append("After=").Append(model.After.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.Wants))
            sb.Append("Wants=").Append(model.Wants.Trim()).Append('\n');
        foreach (var extra in model.ExtraUnitLines.Where(l => !string.IsNullOrWhiteSpace(l)))
            sb.Append(extra.Trim()).Append('\n');

        sb.Append('\n');
        sb.Append("[Service]\n");
        if (!string.IsNullOrWhiteSpace(model.ServiceType))
            sb.Append("Type=").Append(model.ServiceType.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.WorkingDirectory))
            sb.Append("WorkingDirectory=").Append(model.WorkingDirectory.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.ExecStart))
            sb.Append("ExecStart=").Append(model.ExecStart.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.Restart))
            sb.Append("Restart=").Append(model.Restart.Trim()).Append('\n');
        if (model.RestartSec > 0)
            sb.Append("RestartSec=").Append(model.RestartSec).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.User))
            sb.Append("User=").Append(model.User.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(model.Group))
            sb.Append("Group=").Append(model.Group.Trim()).Append('\n');

        foreach (var env in model.Environment.Where(e => !string.IsNullOrWhiteSpace(e.Key)))
        {
            sb.Append(FormatEnvironmentLine(env)).Append('\n');
        }

        foreach (var extra in model.ExtraServiceLines.Where(l => !string.IsNullOrWhiteSpace(l)))
            sb.Append(extra.Trim()).Append('\n');

        sb.Append('\n');
        sb.Append("[Install]\n");
        if (!string.IsNullOrWhiteSpace(model.WantedBy))
            sb.Append("WantedBy=").Append(model.WantedBy.Trim()).Append('\n');
        foreach (var extra in model.ExtraInstallLines.Where(l => !string.IsNullOrWhiteSpace(l)))
            sb.Append(extra.Trim()).Append('\n');

        return PosixShellEscaper.NormalizeToLf(sb.ToString());
    }

    public static SystemdUnitModelDto CreateAspNetTemplate(
        string unitName,
        string? description = null,
        string? workingDirectory = null,
        string? execStart = null,
        string? user = null)
        => CreateComprehensiveTemplate(unitName, description, workingDirectory, execStart, user).Model;

    public static (SystemdUnitModelDto Model, string RawContent) CreateComprehensiveTemplate(
        string unitName,
        string? description = null,
        string? workingDirectory = null,
        string? execStart = null,
        string? user = null,
        string? group = null,
        IReadOnlyList<EnvVarPairDto>? extractedEnvVars = null,
        string? envMergeComment = null)
        => RenderFromTemplate(
            DefaultAspNetTemplateSource,
            unitName,
            description,
            workingDirectory,
            execStart,
            user,
            group,
            extractedEnvVars,
            envMergeComment);

    public static (SystemdUnitModelDto Model, string RawContent) RenderFromTemplate(
        string templateSource,
        string unitName,
        string? description = null,
        string? workingDirectory = null,
        string? execStart = null,
        string? user = null,
        string? group = null,
        IReadOnlyList<EnvVarPairDto>? extractedEnvVars = null,
        string? envMergeComment = null)
    {
        var validUnit = PosixShellEscaper.ValidateUnitName(unitName);
        var shortName = StripServiceSuffix(validUnit);

        var desc = !string.IsNullOrWhiteSpace(description)
            ? description.Trim()
            : $"ASP.NET Core Service ({shortName})";
        var workDir = !string.IsNullOrWhiteSpace(workingDirectory)
            ? workingDirectory.Trim()
            : $"/var/www/{shortName}";
        var exec = !string.IsNullOrWhiteSpace(execStart)
            ? execStart.Trim()
            : $"/usr/bin/dotnet {workDir}/{shortName}.dll";
        var runUser = !string.IsNullOrWhiteSpace(user) ? user.Trim() : "www-data";
        var runGroup = !string.IsNullOrWhiteSpace(group) ? group.Trim() : runUser;
        var exampleNonRootUser = string.Equals(runUser, "root", StringComparison.Ordinal) ? shortName : runUser;

        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["unitName"] = validUnit,
            ["shortName"] = shortName,
            ["description"] = desc,
            ["workingDirectory"] = workDir,
            ["execStart"] = exec,
            ["user"] = runUser,
            ["group"] = runGroup,
            ["exampleNonRootUser"] = exampleNonRootUser,
        };

        var normalizedTemplate = PosixShellEscaper.NormalizeToLf(
            string.IsNullOrWhiteSpace(templateSource) ? DefaultAspNetTemplateSource : templateSource);

        var rendered = TemplatePlaceholderRegex().Replace(
            normalizedTemplate,
            match => tokens.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);

        if (extractedEnvVars is { Count: > 0 })
        {
            rendered = MergeTemplateEnvironmentVariables(
                rendered,
                extractedEnvVars,
                envMergeComment ?? DefaultEnvMergeComment);
        }

        var raw = PosixShellEscaper.NormalizeToLf(rendered);
        var model = Parse(validUnit, raw);
        return (model, raw);
    }

    private static string MergeTemplateEnvironmentVariables(
        string renderedContent,
        IReadOnlyList<EnvVarPairDto> incomingEnvVars,
        string? commentLine)
    {
        var incomingMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var incomingOrder = new List<string>();
        foreach (var env in incomingEnvVars)
        {
            if (string.IsNullOrWhiteSpace(env.Key))
            {
                continue;
            }

            var key = env.Key.Trim();
            var value = env.Value ?? string.Empty;
            if (!incomingMap.ContainsKey(key))
            {
                incomingOrder.Add(key);
            }
            incomingMap[key] = value;
        }

        if (incomingOrder.Count == 0)
        {
            return renderedContent;
        }

        var lines = renderedContent.Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var mergedKeys = new HashSet<string>(StringComparer.Ordinal);
        var lastEnvLineIdx = -1;
        var currentSection = string.Empty;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            if (currentSection == "service" &&
                TryParseActiveKeyValue(lines[i], out var key, out var value) &&
                key.Equals("Environment", StringComparison.OrdinalIgnoreCase))
            {
                lastEnvLineIdx = i;
                var pairs = ParseEnvironmentLine(value).ToList();
                if (pairs.Count == 1 && incomingMap.TryGetValue(pairs[0].Key, out var overrideVal))
                {
                    lines[i] = FormatEnvironmentLine(new EnvVarPairDto(pairs[0].Key, overrideVal));
                    mergedKeys.Add(pairs[0].Key);
                }
            }
        }

        var remainingKeys = incomingOrder.Where(k => !mergedKeys.Contains(k)).ToList();
        if (remainingKeys.Count > 0)
        {
            var insertBlock = new List<string>();
            int insertIdx;

            if (lastEnvLineIdx >= 0)
            {
                insertIdx = lastEnvLineIdx + 1;
                if (!string.IsNullOrWhiteSpace(lines[lastEnvLineIdx]))
                {
                    insertBlock.Add(string.Empty);
                }
            }
            else
            {
                var bounds = FindSectionBounds(lines, "service");
                if (bounds is null)
                {
                    EnsureSection(lines, "[Service]");
                    bounds = FindSectionBounds(lines, "service");
                }
                var (bodyStart, bodyEnd) = bounds!.Value;
                insertIdx = GetSectionInsertIndex(lines, bodyStart, bodyEnd);
                if (insertIdx > bodyStart && !string.IsNullOrWhiteSpace(lines[insertIdx - 1]))
                {
                    insertBlock.Add(string.Empty);
                }
            }

            if (!string.IsNullOrWhiteSpace(commentLine))
            {
                var trimmedComment = commentLine.Trim();
                insertBlock.Add(trimmedComment.StartsWith('#') ? trimmedComment : $"# {trimmedComment}");
            }

            foreach (var key in remainingKeys)
            {
                insertBlock.Add(FormatEnvironmentLine(new EnvVarPairDto(key, incomingMap[key])));
            }

            lines.InsertRange(insertIdx, insertBlock);
        }

        return PosixShellEscaper.NormalizeToLf(string.Join('\n', lines));
    }

    public static string Patch(SystemdPatchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.BaseContent))
        {
            var (_, generated) = CreateComprehensiveTemplate(
                string.IsNullOrWhiteSpace(request.UnitName) ? "myapp.service" : request.UnitName,
                request.Description,
                request.WorkingDirectory,
                request.ExecStart,
                request.User,
                request.Group,
                request.Environment);

            var remainder = request with
            {
                BaseContent = generated,
                UnitName = null,
                Description = null,
                WorkingDirectory = null,
                ExecStart = null,
                User = null,
                Group = request.Group is not null && string.IsNullOrWhiteSpace(request.Group) ? "" : null,
                PreviousUnitName = null,
                PreviousUser = null,
                PreviousWorkingDirectory = null
            };
            return Patch(remainder);
        }

        var normalized = PosixShellEscaper.NormalizeToLf(request.BaseContent);
        var lines = normalized.Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        // [Unit]
        PatchSingleKey(lines, "unit", "[Unit]", "Description", request.Description);
        PatchSingleKey(lines, "unit", "[Unit]", "After", request.After, insertAfterKey: "Description");
        PatchSingleKey(lines, "unit", "[Unit]", "Wants", request.Wants, insertAfterKey: "After");

        // [Service]
        PatchSingleKey(lines, "service", "[Service]", "Type", request.ServiceType);
        PatchSingleKey(lines, "service", "[Service]", "User", request.User);
        PatchSingleKey(lines, "service", "[Service]", "Group", request.Group, insertAfterKey: "User");
        PatchSingleKey(lines, "service", "[Service]", "WorkingDirectory", request.WorkingDirectory);
        PatchSingleKey(lines, "service", "[Service]", "ExecStart", request.ExecStart, insertAfterKey: "WorkingDirectory");
        PatchSingleKey(lines, "service", "[Service]", "Restart", request.Restart);
        if (request.RestartSec.HasValue)
        {
            PatchSingleKey(
                lines,
                "service",
                "[Service]",
                "RestartSec",
                request.RestartSec.Value > 0 ? request.RestartSec.Value.ToString() : string.Empty,
                insertAfterKey: "Restart");
        }

        // [Install]
        PatchSingleKey(lines, "install", "[Install]", "WantedBy", request.WantedBy);

        // Linked smart updates (preserve user customizations & never uncomment sandbox directives)
        ApplyLinkedGroupUpdate(lines, request);
        ApplyLinkedReadWritePathsUpdate(lines, request);
        ApplyLinkedSyslogIdentifierUpdate(lines, request);

        // Multi-valued Environment=
        if (request.Environment is not null)
        {
            lines = PatchEnvironmentLines(lines, request.Environment);
        }

        return PosixShellEscaper.NormalizeToLf(string.Join('\n', lines));
    }

    private static void PatchSingleKey(
        List<string> lines,
        string sectionName,
        string canonicalHeader,
        string keyName,
        string? newValue,
        string? insertAfterKey = null)
    {
        if (newValue is null)
        {
            return;
        }

        var matchedIndices = new List<int>();
        var currentSection = string.Empty;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            if (!string.Equals(currentSection, sectionName, StringComparison.Ordinal))
            {
                continue;
            }

            if (TryParseActiveKeyValue(lines[i], out var key, out _) &&
                key.Equals(keyName, StringComparison.OrdinalIgnoreCase))
            {
                matchedIndices.Add(i);
            }
        }

        if (string.IsNullOrWhiteSpace(newValue))
        {
            for (var i = matchedIndices.Count - 1; i >= 0; i--)
            {
                lines.RemoveAt(matchedIndices[i]);
            }

            return;
        }

        var formatted = $"{keyName}={newValue.Trim()}";
        if (matchedIndices.Count > 0)
        {
            lines[matchedIndices[0]] = formatted;
            for (var i = matchedIndices.Count - 1; i >= 1; i--)
            {
                lines.RemoveAt(matchedIndices[i]);
            }

            return;
        }

        var bounds = FindSectionBounds(lines, sectionName);
        if (bounds is null)
        {
            EnsureSection(lines, canonicalHeader);
            bounds = FindSectionBounds(lines, sectionName);
        }

        var (bodyStart, bodyEnd) = bounds!.Value;
        var insertIdx = -1;

        if (!string.IsNullOrEmpty(insertAfterKey))
        {
            for (var i = bodyStart; i < bodyEnd; i++)
            {
                if (TryParseActiveKeyValue(lines[i], out var key, out _) &&
                    key.Equals(insertAfterKey, StringComparison.OrdinalIgnoreCase))
                {
                    insertIdx = i + 1;
                }
            }
        }

        if (insertIdx < 0)
        {
            insertIdx = GetSectionInsertIndex(lines, bodyStart, bodyEnd);
        }

        lines.Insert(insertIdx, formatted);
    }

    private static void ApplyLinkedGroupUpdate(List<string> lines, SystemdPatchRequest request)
    {
        if (request.Group is not null ||
            string.IsNullOrWhiteSpace(request.User) ||
            string.IsNullOrWhiteSpace(request.PreviousUser))
        {
            return;
        }

        var oldUser = request.PreviousUser.Trim();
        var newUser = request.User.Trim();
        if (string.Equals(oldUser, newUser, StringComparison.Ordinal))
        {
            return;
        }

        var currentSection = string.Empty;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            if (currentSection == "service" &&
                TryParseActiveKeyValue(lines[i], out var key, out var value) &&
                key.Equals("Group", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(value, oldUser, StringComparison.Ordinal))
            {
                lines[i] = $"Group={newUser}";
            }
        }
    }

    private static void ApplyLinkedReadWritePathsUpdate(List<string> lines, SystemdPatchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.WorkingDirectory) ||
            string.IsNullOrWhiteSpace(request.PreviousWorkingDirectory))
        {
            return;
        }

        var oldDir = request.PreviousWorkingDirectory.Trim();
        var newDir = request.WorkingDirectory.Trim();
        if (string.Equals(oldDir, newDir, StringComparison.Ordinal))
        {
            return;
        }

        var currentSection = string.Empty;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            if (currentSection != "service")
            {
                continue;
            }

            if (TryParseActiveKeyValue(lines[i], out var key, out var value) &&
                key.Equals("ReadWritePaths", StringComparison.OrdinalIgnoreCase))
            {
                if (TryReplacePathToken(value, oldDir, newDir, out var updatedValue))
                {
                    lines[i] = $"ReadWritePaths={updatedValue}";
                }
                continue;
            }

            var commentMatch = CommentedReadWritePathsRegex().Match(lines[i]);
            if (commentMatch.Success &&
                TryReplacePathToken(commentMatch.Groups[2].Value, oldDir, newDir, out var updatedCommentValue))
            {
                lines[i] = $"{commentMatch.Groups[1].Value}{updatedCommentValue}";
            }
        }
    }

    private static bool TryReplacePathToken(string rawValue, string oldDir, string newDir, out string updatedValue)
    {
        var tokens = rawValue.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var changed = false;
        for (var i = 0; i < tokens.Length; i++)
        {
            if (string.Equals(tokens[i], oldDir, StringComparison.Ordinal))
            {
                tokens[i] = newDir;
                changed = true;
            }
        }

        updatedValue = changed ? string.Join(' ', tokens) : rawValue;
        return changed;
    }

    private static void ApplyLinkedSyslogIdentifierUpdate(List<string> lines, SystemdPatchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UnitName))
        {
            return;
        }

        var newShort = StripServiceSuffix(request.UnitName.Trim());
        if (string.IsNullOrEmpty(newShort))
        {
            return;
        }

        var oldShort = !string.IsNullOrWhiteSpace(request.PreviousUnitName)
            ? StripServiceSuffix(request.PreviousUnitName.Trim())
            : null;

        var currentSection = string.Empty;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            if (currentSection == "service" &&
                TryParseActiveKeyValue(lines[i], out var key, out var value) &&
                key.Equals("SyslogIdentifier", StringComparison.OrdinalIgnoreCase) &&
                (oldShort is null || string.Equals(value, oldShort, StringComparison.Ordinal)))
            {
                lines[i] = $"SyslogIdentifier={newShort}";

                if (i > 0 && !string.IsNullOrEmpty(oldShort) && lines[i - 1].TrimStart().StartsWith('#'))
                {
                    lines[i - 1] = Regex.Replace(
                        lines[i - 1],
                        $@"journalctl -t {Regex.Escape(oldShort)}(?=\s|$)",
                        $"journalctl -t {newShort}",
                        RegexOptions.CultureInvariant);
                }
            }
        }
    }

    private static List<string> PatchEnvironmentLines(List<string> lines, IReadOnlyList<EnvVarPairDto> rawDesired)
    {
        var desired = rawDesired
            .Where(e => !string.IsNullOrWhiteSpace(e.Key))
            .Select(e => new EnvVarPairDto(e.Key.Trim(), e.Value ?? string.Empty))
            .ToList();

        var existingEnv = new List<(int LineIndex, string Key, string Value)>();
        var currentSection = string.Empty;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            if (currentSection == "service" &&
                TryParseActiveKeyValue(lines[i], out var key, out var value) &&
                key.Equals("Environment", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var pair in ParseEnvironmentLine(value))
                {
                    existingEnv.Add((i, pair.Key, pair.Value));
                }
            }
        }

        if (existingEnv.Count == desired.Count &&
            existingEnv.Zip(desired, (e, d) =>
                string.Equals(e.Key, d.Key, StringComparison.Ordinal) &&
                string.Equals(e.Value, d.Value, StringComparison.Ordinal)).All(match => match))
        {
            return lines;
        }

        var availableByKey = new Dictionary<string, Queue<(int LineIndex, string Value)>>(StringComparer.Ordinal);
        foreach (var entry in existingEnv)
        {
            if (!availableByKey.TryGetValue(entry.Key, out var queue))
            {
                queue = new Queue<(int, string)>();
                availableByKey[entry.Key] = queue;
            }
            queue.Enqueue((entry.LineIndex, entry.Value));
        }

        var updates = new Dictionary<int, string?>();
        var keptIndices = new List<int>();
        var toInsert = new List<string>();

        foreach (var d in desired)
        {
            if (availableByKey.TryGetValue(d.Key, out var queue) && queue.Count > 0)
            {
                var (idx, existingValue) = queue.Dequeue();
                if (!string.Equals(existingValue, d.Value, StringComparison.Ordinal))
                {
                    updates[idx] = FormatEnvironmentLine(d);
                }
                keptIndices.Add(idx);
            }
            else
            {
                toInsert.Add(FormatEnvironmentLine(d));
            }
        }

        foreach (var queue in availableByKey.Values)
        {
            while (queue.Count > 0)
            {
                var (idx, _) = queue.Dequeue();
                updates[idx] = null;
            }
        }

        var anchorIdx = -1;
        if (toInsert.Count > 0)
        {
            if (keptIndices.Count > 0)
            {
                anchorIdx = keptIndices.Max();
            }
            else if (existingEnv.Count > 0)
            {
                anchorIdx = existingEnv[0].LineIndex - 1;
            }
            else
            {
                var bounds = FindSectionBounds(lines, "service");
                if (bounds is null)
                {
                    EnsureSection(lines, "[Service]");
                    bounds = FindSectionBounds(lines, "service");
                }
                var (bodyStart, bodyEnd) = bounds!.Value;
                anchorIdx = GetSectionInsertIndex(lines, bodyStart, bodyEnd) - 1;
            }
        }

        var rebuilt = new List<string>(lines.Count + toInsert.Count);
        if (anchorIdx < 0 && toInsert.Count > 0)
        {
            rebuilt.AddRange(toInsert);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            if (updates.TryGetValue(i, out var replacement))
            {
                if (replacement is not null)
                {
                    rebuilt.Add(replacement);
                }
            }
            else
            {
                rebuilt.Add(lines[i]);
            }

            if (i == anchorIdx && toInsert.Count > 0)
            {
                rebuilt.AddRange(toInsert);
            }
        }

        return rebuilt;
    }

    private static (int BodyStart, int BodyEnd)? FindSectionBounds(List<string> lines, string sectionName)
    {
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                var name = trimmed[1..^1].Trim();
                if (start >= 0)
                {
                    return (start, i);
                }

                if (name.Equals(sectionName, StringComparison.OrdinalIgnoreCase))
                {
                    start = i + 1;
                }
            }
        }

        return start >= 0 ? (start, lines.Count) : null;
    }

    private static void EnsureSection(List<string> lines, string canonicalHeader)
    {
        if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.Add(string.Empty);
        }

        lines.Add(canonicalHeader);
    }

    private static int GetSectionInsertIndex(List<string> lines, int bodyStart, int bodyEnd)
    {
        for (var i = bodyEnd - 1; i >= bodyStart; i--)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                return i + 1;
            }
        }

        return bodyStart;
    }

    private static bool TryParseActiveKeyValue(string rawLine, out string key, out string value)
    {
        var line = rawLine.Trim();
        if (string.IsNullOrEmpty(line) ||
            line.StartsWith('#') ||
            line.StartsWith(';') ||
            (line.StartsWith('[') && line.EndsWith(']')))
        {
            key = string.Empty;
            value = string.Empty;
            return false;
        }

        var eqIdx = line.IndexOf('=');
        if (eqIdx <= 0)
        {
            key = string.Empty;
            value = string.Empty;
            return false;
        }

        key = line[..eqIdx].Trim();
        value = line[(eqIdx + 1)..].Trim();
        return true;
    }

    private static string StripServiceSuffix(string unitName)
        => unitName.EndsWith(".service", StringComparison.OrdinalIgnoreCase)
            ? unitName[..^".service".Length]
            : unitName;

    private static string FormatEnvironmentLine(EnvVarPairDto env)
    {
        var val = env.Value ?? string.Empty;
        var needsQuotes = val.Contains(' ') || val.Contains('"') || val.Contains(';');
        var formatted = needsQuotes
            ? $"\"{env.Key.Trim()}={val.Replace("\"", "\\\"", StringComparison.Ordinal)}\""
            : $"{env.Key.Trim()}={val}";
        return $"Environment={formatted}";
    }

    private static IEnumerable<EnvVarPairDto> ParseEnvironmentLine(string raw)
    {
        var val = raw.Trim();
        if (val.Length >= 2 && val.StartsWith('"') && val.EndsWith('"'))
        {
            val = val[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal);
        }

        var idx = val.IndexOf('=');
        if (idx > 0)
        {
            yield return new EnvVarPairDto(val[..idx].Trim(), val[(idx + 1)..]);
        }
    }
}
