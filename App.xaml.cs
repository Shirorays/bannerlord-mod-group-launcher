using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BannerlordGroupLauncher.Services;
using BannerlordGroupLauncher.ViewModels;
using BannerlordGroupLauncher.Views;

namespace BannerlordGroupLauncher;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        // 全局未处理异常兜底：记录日志后尽量保活，避免直接闪退。
        DispatcherUnhandledException += OnDispatcherUnhandled;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandled;
        TaskScheduler.UnobservedTaskException += OnTaskUnobserved;

        try
        {
            // 恢复上次保存的界面语言（缺失 / 损坏回退默认中文）。
            var ui = new UiStateRepository().Load();
            LocalizationService.Instance.Apply(ui.Language);

            var main = new MainWindow { DataContext = new MainViewModel() };
            main.Show();
        }
        catch (Exception ex)
        {
            CrashLogger.Log(ex, "启动失败");
            MessageBox.Show($"程序启动失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>UI 线程未处理异常：记录日志、标记已处理并给出友好提示。</summary>
    private void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLogger.Log(e.Exception, "UI 线程未处理异常");
        e.Handled = true;
        ShowFriendlyError(e.Exception);
    }

    /// <summary>后台线程未处理异常：记录日志（不强行终止进程）。</summary>
    private void OnDomainUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex) CrashLogger.Log(ex, "后台线程未处理异常");
    }

    /// <summary>未观察的任务异常：标记已观察并记录日志。</summary>
    private void OnTaskUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        CrashLogger.Log(e.Exception, "未观察的任务异常");
        e.SetObserved();
    }

    private static void ShowFriendlyError(Exception ex)
    {
        try
        {
            MessageBox.Show(
                $"程序遇到一个未预期的问题，已尽量保留当前数据。\n\n{ex.Message}",
                "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch
        {
            // 弹窗本身失败不再抛出。
        }
    }
}
