using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ComenDemo.App;

public partial class App : System.Windows.Application
{
    private static Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // UI 线程未处理异常：写日志并吞掉，避免直接闪退
        DispatcherUnhandledException += (_, args) =>
        {
            WriteCrashLog("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };

        // 非 UI 线程未处理异常
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                WriteCrashLog($"UnhandledException IsTerminating={args.IsTerminating}", ex);
        };

        // 后台 Task 未观察异常（常见于 fire-and-forget）
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        // 禁止双开：同一时间只允许一个进程运行（避免抢占监听端口）
        _singleInstanceMutex = new Mutex(true, @"Local\ComenBloodAnalyzerDemo_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show("程序已在运行中，不能重复打开。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
        }
        catch
        {
            // ignore
        }

        base.OnExit(e);
    }

    public static void WriteCrashLog(string source, Exception ex)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ComenBloodAnalyzerDemo", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd}.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t{source}\n{ex}\n\n");
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>安全切回 UI 线程，窗口关闭中则跳过，避免 Invoke 抛异常导致进程退出。</summary>
    public static void SafeUi(Dispatcher? dispatcher, Action action)
    {
        if (dispatcher == null || action == null)
            return;
        try
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                return;

            if (dispatcher.CheckAccess())
            {
                action();
                return;
            }

            dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
        catch (Exception ex)
        {
            WriteCrashLog("SafeUi", ex);
        }
    }

    /// <summary>从程序集内嵌资源加载 ICO（托盘图标用，不依赖外部文件路径）。</summary>
    public static System.Drawing.Icon? LoadEmbeddedIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/LIS.ico");
            var info = GetResourceStream(uri);
            if (info?.Stream == null)
                return null;
            using var ms = new MemoryStream();
            info.Stream.CopyTo(ms);
            ms.Position = 0;
            using var icon = new System.Drawing.Icon(ms);
            return (System.Drawing.Icon)icon.Clone();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>从程序集内嵌资源加载图标为 BitmapFrame（窗口 Icon 用）。</summary>
    public static BitmapFrame? LoadEmbeddedIconBitmap()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/LIS.ico");
            return BitmapFrame.Create(uri);
        }
        catch
        {
            return null;
        }
    }
}
