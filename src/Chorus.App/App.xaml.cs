using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Chorus.App.Services;

namespace Chorus.App;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    private Window? _window;

    public App()
    {
        InitializeComponent();

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrashLog("AppDomain", e.ExceptionObject as Exception);
        UnhandledException += (_, e) =>
        {
            WriteCrashLog("Xaml", e.Exception);
            e.Handled = false;
        };

        _singleInstanceMutex = new Mutex(true, @"Local\Chorus.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            // 第二个实例（深链点击拉起）：把导入请求写进待处理文件，
            // 已运行的实例在窗口激活时消费，自己直接退出
            var request = Chorus.Core.Interop.DeepLink.ParseArgs(
                Environment.GetCommandLineArgs().Skip(1));
            if (request is not null)
            {
                try
                {
                    var dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Chorus");
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(
                        Path.Combine(dir, "pending-import.txt"),
                        request.Url + "\n" + (request.Name ?? ""));
                }
                catch
                {
                    // 写不进去就放弃这次导入
                }
            }
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            if (_singleInstanceMutex is null)
            {
                Exit();
                return;
            }

            Ui.Initialize(DispatcherQueue.GetForCurrentThread());
            AppServices.Initialize();

            // 主题与语言要在窗口创建前定下来：RequestedTheme 一旦被窗口用着再改，
            // 已打开的页面不会自动换肤。
            ThemeService.ApplyFromSettings(AppServices.Settings);
            Loc.SetLanguage(AppServices.Settings.Language);

            _window = new MainWindow();
            AppServices.MainWindow = _window;
            _window.Activate();
            AppServices.SubscriptionsVm.StartAutomaticUpdates();
        }
        catch (Exception ex)
        {
            WriteCrashLog("OnLaunched", ex);
            throw;
        }
    }

    internal static void WriteCrashLog(string source, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chorus");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}]{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 崩溃日志写入失败时不做任何事
        }
    }
}
