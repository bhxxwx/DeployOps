using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using DeployOps.Server.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Web.WebView2.Core;

namespace DeployOps.Desktop;

public partial class MainWindow : Window
{
    private const string MaximizeGeometry = "M 1,1 H 9 V 9 H 1 Z";
    private const string RestoreGeometry = "M 1,3 H 7 V 9 H 1 Z M 3,3 V 1 H 9 V 7 H 7";

    private readonly string[] _args;
    private readonly Serilog.ILogger? _logger;
    private WebApplication? _webApp;
    private string? _targetUrl;
    private bool _isShuttingDown;
    private bool _isDarkTheme;

    public MainWindow(string[] args, Serilog.ILogger? logger)
    {
        InitializeComponent();
        _args = args;
        _logger = logger;
        _isDarkTheme = LoadSavedThemePreference();
        ApplyTheme(_isDarkTheme);
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        NativeWindowHelper.ApplyWindowCornerPreference(this);
        NativeWindowHelper.ApplyWindowTheme(this, _isDarkTheme);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Padding = new Thickness(7);
            RootBorder.BorderThickness = new Thickness(0);
            MaxRestorePath.Data = Geometry.Parse(RestoreGeometry);
        }
        else
        {
            RootBorder.Padding = new Thickness(0);
            RootBorder.BorderThickness = new Thickness(1);
            MaxRestorePath.Data = Geometry.Parse(MaximizeGeometry);
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaxRestoreButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => Close();

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "正在启动本地 ASP.NET Core 服务引擎...";
            var baseDir = AppContext.BaseDirectory;
            var webRoot = ResolveWebRoot(baseDir);

            var explicitUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
            var listenUrl = string.IsNullOrWhiteSpace(explicitUrls)
                ? DeployOpsServerHost.ResolveAvailableLoopbackUrl(5080)
                : explicitUrls;

            var serverArgs = _args.Where(a => !a.Equals("--dev", StringComparison.OrdinalIgnoreCase)).ToArray();
            var webApp = DeployOpsServerHost.BuildApp(serverArgs, baseDir, webRoot, listenUrl);
            await webApp.StartAsync();

            if (_isShuttingDown)
            {
                await webApp.StopAsync();
                await webApp.DisposeAsync();
                return;
            }
            _webApp = webApp;

            var boundUrl = _webApp.Urls.FirstOrDefault() ?? listenUrl;
            var useDevFrontend = _args.Any(a => a.Equals("--dev", StringComparison.OrdinalIgnoreCase));
            var devEnvUrl = Environment.GetEnvironmentVariable("DEPLOYOPS_DEV_URL");
            _targetUrl = !string.IsNullOrWhiteSpace(devEnvUrl)
                ? devEnvUrl
                : (useDevFrontend ? "http://127.0.0.1:5173" : boundUrl);

            EndpointPillText.Text = boundUrl.Replace("http://", string.Empty, StringComparison.OrdinalIgnoreCase);

            _logger?.Information("内嵌服务启动成功 | BoundUrl={BoundUrl} | TargetUrl={TargetUrl} | WebRoot={WebRoot}",
                boundUrl, _targetUrl, webRoot);

            StatusText.Text = "正在加载 WebView2 工作台界面...";
            await InitializeWebViewAsync(_targetUrl);
        }
        catch (ObjectDisposedException) when (_isShuttingDown)
        {
            // Window closed during startup
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            _logger?.Error(ex, "未检测到 Microsoft Edge WebView2 运行时");
            EndpointPillText.Text = "WebView2 缺失";
            ShowStartupError("未检测到 Microsoft Edge WebView2 Runtime。本地服务已启动，您可以点击下方按钮直接在浏览器访问或安装 WebView2 运行时。");
        }
        catch (Exception ex)
        {
            _logger?.Fatal(ex, "DeployOps 桌面外壳初始化失败");
            EndpointPillText.Text = "启动异常";
            ShowStartupError($"初始化失败：{ex.Message}");
        }
    }

    private async Task InitializeWebViewAsync(string url)
    {
        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeployOps",
            "webview2");
        Directory.CreateDirectory(userDataFolder);

        var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        if (_isShuttingDown) return;

        await WebView.EnsureCoreWebView2Async(env);
        if (_isShuttingDown || WebView.CoreWebView2 is null) return;

        ApplyWebViewBackground(_isDarkTheme);
        WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        WebView.CoreWebView2.Settings.AreDevToolsEnabled = true;

        WebView.CoreWebView2.WebMessageReceived += (_, args) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                if (doc.RootElement.TryGetProperty("type", out var typeProp) &&
                    typeProp.GetString() == "theme-changed" &&
                    doc.RootElement.TryGetProperty("theme", out var themeProp))
                {
                    var isDark = !string.Equals(themeProp.GetString(), "light", StringComparison.OrdinalIgnoreCase);
                    Dispatcher.Invoke(() =>
                    {
                        ApplyTheme(isDark);
                        SaveThemePreference(isDark);
                    });
                }
            }
            catch
            {
                // Ignore unrelated messages
            }
        };

        WebView.CoreWebView2.NewWindowRequested += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Uri))
            {
                args.Handled = true;
                try
                {
                    Process.Start(new ProcessStartInfo(args.Uri) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    _logger?.Warning(ex, "打开外部链接失败: {Uri}", args.Uri);
                }
            }
        };

        WebView.NavigationCompleted += (_, args) =>
        {
            if (args.IsSuccess)
            {
                SplashOverlay.Visibility = Visibility.Collapsed;
                WebView.Visibility = Visibility.Visible;
            }
            else
            {
                _logger?.Warning("WebView2 页面导航失败: WebErrorStatus={Status}", args.WebErrorStatus);
                ShowStartupError($"页面加载失败 ({args.WebErrorStatus})，可尝试点击下方按钮在系统浏览器中打开。");
            }
        };

        WebView.Source = new Uri(url);
    }

    private void ApplyTheme(bool isDark)
    {
        _isDarkTheme = isDark;

        if (isDark)
        {
            SetBrush("ShellBackgroundBrush", "#020617");
            SetBrush("TitleBarBackgroundBrush", "#0F172A");
            SetBrush("ShellBorderBrush", "#1E293B");
            SetBrush("TitleForegroundBrush", "#F1F5F9");
            SetBrush("MutedForegroundBrush", "#94A3B8");
            SetBrush("CaptionHoverBrush", "#1E293B");
            SetBrush("PillBackgroundBrush", "#1E293B");
            SetBrush("PillBorderBrush", "#334155");
            SetBrush("PillForegroundBrush", "#34D399");
        }
        else
        {
            SetBrush("ShellBackgroundBrush", "#F8FAFC");
            SetBrush("TitleBarBackgroundBrush", "#FFFFFF");
            SetBrush("ShellBorderBrush", "#E2E8F0");
            SetBrush("TitleForegroundBrush", "#0F172A");
            SetBrush("MutedForegroundBrush", "#64748B");
            SetBrush("CaptionHoverBrush", "#F1F5F9");
            SetBrush("PillBackgroundBrush", "#F1F5F9");
            SetBrush("PillBorderBrush", "#CBD5E1");
            SetBrush("PillForegroundBrush", "#059669");
        }

        NativeWindowHelper.ApplyWindowTheme(this, isDark);
        ApplyWebViewBackground(isDark);
    }

    private void ApplyWebViewBackground(bool isDark)
    {
        if (WebView.CoreWebView2 is null) return;
        WebView.DefaultBackgroundColor = isDark
            ? System.Drawing.Color.FromArgb(255, 2, 6, 23)
            : System.Drawing.Color.FromArgb(255, 248, 250, 252);
    }

    private void SetBrush(string key, string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        Resources[key] = new SolidColorBrush(color);
    }

    private static string ThemePreferencePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeployOps",
        "desktop-theme.txt");

    private static bool LoadSavedThemePreference()
    {
        try
        {
            if (File.Exists(ThemePreferencePath))
            {
                var content = File.ReadAllText(ThemePreferencePath).Trim();
                return !string.Equals(content, "light", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // ignore
        }
        return true;
    }

    private static void SaveThemePreference(bool isDark)
    {
        try
        {
            var dir = Path.GetDirectoryName(ThemePreferencePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ThemePreferencePath, isDark ? "dark" : "light");
        }
        catch
        {
            // ignore
        }
    }

    private void ShowStartupError(string message)
    {
        StatusText.Text = message;
        StatusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
        ErrorActionsPanel.Visibility = Visibility.Visible;
    }

    private void OpenBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_targetUrl))
        {
            Process.Start(new ProcessStartInfo(_targetUrl) { UseShellExecute = true });
        }
    }

    private void DownloadRuntimeButton_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/")
        {
            UseShellExecute = true
        });
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        _isShuttingDown = true;
        _logger?.Information("窗口正在关闭，交由宿主优雅停止内嵌服务...");
    }

    internal async Task ShutdownServerAsync()
    {
        var webApp = Interlocked.Exchange(ref _webApp, null);
        if (webApp is null)
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            await Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await webApp.StopAsync(cts.Token);
                await webApp.DisposeAsync();
            });
            _logger?.Information("内嵌服务已优雅关闭 ({ElapsedMs} ms)", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "关闭内嵌服务时出现警告 ({ElapsedMs} ms)", sw.ElapsedMilliseconds);
        }
    }

    private static string ResolveWebRoot(string baseDir)
    {
        var localWwwRoot = Path.Combine(baseDir, "wwwroot");
        if (Directory.Exists(localWwwRoot))
        {
            return localWwwRoot;
        }

        var dir = new DirectoryInfo(baseDir);
        while (dir is not null)
        {
            var devServerWwwRoot = Path.Combine(dir.FullName, "src", "DeployOps.Server", "wwwroot");
            if (Directory.Exists(devServerWwwRoot))
            {
                return devServerWwwRoot;
            }
            dir = dir.Parent;
        }

        Directory.CreateDirectory(localWwwRoot);
        return localWwwRoot;
    }
}
