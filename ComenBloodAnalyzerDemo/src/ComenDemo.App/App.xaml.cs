using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ComenDemo.App.Models;
using ComenDemo.App.Services;

namespace ComenDemo.App;

public partial class App : System.Windows.Application
{
    private static Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 托盘常驻程序：选择实例弹窗关闭时不能触发“最后窗口关闭即退出”
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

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

        // 多实例：每个实例名一个互斥体；同名实例不能重复运行，不同名可并行。
        var instanceArg = ParseInstanceArg(e.Args);
        if (instanceArg is { Length: 0 })
        {
            System.Windows.MessageBox.Show("参数 --instance 缺少实例名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        if (!string.IsNullOrWhiteSpace(instanceArg))
        {
            var instance = InstanceManager.Resolve(instanceArg);
            if (!TryAcquireMutex(instance.MutexName, out _singleInstanceMutex))
            {
                System.Windows.MessageBox.Show($"实例「{instance.Name}」已在运行中，不能重复打开。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
            ActivateInstance(instance);
        }
        else
        {
            // 无参数：默认实例；默认实例已在运行时让用户新建/重开其他实例
            if (TryAcquireMutex(InstanceManager.Default.MutexName, out _singleInstanceMutex))
            {
                ActivateInstance(InstanceManager.Default);
            }
            else if (!PromptAndActivateOtherInstance())
            {
                Shutdown();
                return;
            }
        }

        base.OnStartup(e);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static void ActivateInstance(AppInstance instance)
    {
        InstanceManager.SetCurrent(instance);
        InstanceManager.EnsureInstanceConfig(instance);
    }

    /// <summary>默认实例已被占用时，弹窗选择已有实例或输入新实例名。</summary>
    private bool PromptAndActivateOtherInstance()
    {
        while (true)
        {
            var dialog = new InstancePickerWindow(
                InstanceManager.GetExistingInstanceNames(),
                InstanceManager.SuggestInstanceName());

            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.SelectedInstanceName))
                return false;

            var instance = InstanceManager.Resolve(dialog.SelectedInstanceName);
            if (!TryAcquireMutex(instance.MutexName, out var mutex))
            {
                System.Windows.MessageBox.Show(
                    $"实例「{instance.Name}」已在运行中，请换一个名称或打开其他实例。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                continue;
            }

            _singleInstanceMutex = mutex;
            ActivateInstance(instance);
            return true;
        }
    }

    private static bool TryAcquireMutex(string name, out Mutex? mutex)
    {
        try
        {
            mutex = new Mutex(true, name, out var createdNew);
            if (createdNew)
                return true;

            mutex.Dispose();
            mutex = null;
            return false;
        }
        catch (Exception ex)
        {
            WriteCrashLog("TryAcquireMutex", ex);
            mutex = null;
            return false;
        }
    }

    /// <summary>解析 --instance 名称 / --instance=名称 / -i 名称；未出现时返回 null。</summary>
    private static string? ParseInstanceArg(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i].Trim();
            if (arg.Equals("--instance", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("-i", StringComparison.OrdinalIgnoreCase))
            {
                return i + 1 < args.Length ? args[i + 1] : string.Empty;
            }
            if (arg.StartsWith("--instance=", StringComparison.OrdinalIgnoreCase))
                return arg["--instance=".Length..];
        }
        return null;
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
            var dir = (InstanceManager.Current ?? InstanceManager.Default).LogDirectory;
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
