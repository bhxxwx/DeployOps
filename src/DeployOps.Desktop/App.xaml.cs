using System.Windows;
using System.Windows.Threading;
using DeployOps.Server.Logging;
using Serilog;

namespace DeployOps.Desktop;

public partial class App : System.Windows.Application
{
    private Serilog.ILogger? _desktopLogger;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var logsDir = SerilogSetup.ResolveAppLogsDirectory();
        var loggerConfig = new LoggerConfiguration();
        SerilogSetup.ConfigureLogger(loggerConfig, null, logsDir);
        _desktopLogger = loggerConfig.CreateLogger().ForContext("SourceContext", "DeployOps.Desktop");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _desktopLogger.Information("DeployOps WPF 桌面外壳启动中 | Args={Args} | LogsDir={LogsDir}", e.Args, logsDir);

        _mainWindow = new MainWindow(e.Args, _desktopLogger);
        MainWindow = _mainWindow;
        _mainWindow.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _desktopLogger?.Fatal(e.Exception, "WPF UI 线程未捕获异常");
        System.Windows.MessageBox.Show(
            $"程序界面发生异常：{e.Exception.Message}",
            "DeployOps 错误",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            _desktopLogger?.Fatal(ex, "AppDomain 未捕获致命异常 (IsTerminating={IsTerminating})", e.IsTerminating);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _desktopLogger?.Error(e.Exception, "后台 Task 未观察到的异常");
        e.SetObserved();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_mainWindow is not null)
        {
            try
            {
                _mainWindow.ShutdownServerAsync().Wait(2000);
            }
            catch (Exception ex)
            {
                _desktopLogger?.Warning(ex, "退出阶段关闭服务超时或异常");
            }
        }

        _desktopLogger?.Information("DeployOps WPF 桌面外壳已退出 (ExitCode={ExitCode})", e.ApplicationExitCode);
        (_desktopLogger as IDisposable)?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
