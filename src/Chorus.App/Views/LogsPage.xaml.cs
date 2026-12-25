using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Chorus.App.Services;
using Chorus.App.ViewModels;

namespace Chorus.App.Views;

/// <summary>
/// 日志页：负责滚动跟随 / 「N 条新日志」浮标 / 复制导出等交互，
/// 筛选与合批逻辑都在 <see cref="LogsViewModel"/> 里。
/// </summary>
public sealed partial class LogsPage : Page
{
    private ScrollViewer? _scroll;
    private bool _stickToEnd = true;
    private bool _programmatic;

    public LogsViewModel? Vm => AppServices.LogsVm;

    public LogsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 先让 VM 进入「挂载」状态，它会把这期间累积的日志补进展示列表
        Vm.Attach();
        Vm.Lines.CollectionChanged += OnLinesChanged;
        Vm.ScrollToEndRequested += ScrollToEnd;
        _scroll = FindScrollViewer(LogList);
        if (_scroll is not null)
            _scroll.ViewChanged += OnViewChanged;
        ScrollToEnd();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Vm.Lines.CollectionChanged -= OnLinesChanged;
        Vm.ScrollToEndRequested -= ScrollToEnd;
        // 页面离开后 VM 不再改展示列表，避免已卸载的列表控件收到集合通知而崩溃
        Vm.Detach();
        if (_scroll is not null)
            _scroll.ViewChanged -= OnViewChanged;
        _scroll = null;
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            if (Vm.ShouldFollow) ScrollToEnd();
            return;
        }
        if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems is not { Count: > 0 } added)
            return;

        if (Vm.ShouldFollow)
            ScrollToEnd();
        else
            Vm.ReportNew(added.Count);
    }

    /// <summary>滚到底部：先把最后一条滚进视口，再校正一次（变高行需要二次布局）。</summary>
    private void ScrollToEnd()
    {
        if (Vm.Lines.Count == 0) return;
        Vm.ClearNew();
        _programmatic = true;
        var last = Vm.Lines[^1];
        LogList.ScrollIntoView(last, ScrollIntoViewAlignment.Default);
        DispatcherQueue?.TryEnqueue(() =>
        {
            _scroll?.ChangeView(null, _scroll.ScrollableHeight, null, disableAnimation: true);
            _stickToEnd = true;
            Vm.MarkAtBottom(true);
            DispatcherQueue?.TryEnqueue(() => _programmatic = false);
        });
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_scroll is null || _programmatic) return;
        var atBottom = _scroll.VerticalOffset >= _scroll.ScrollableHeight - 24;
        if (atBottom == _stickToEnd) return;
        _stickToEnd = atBottom;
        Vm.MarkAtBottom(atBottom);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv) return sv;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }

    // ==================== 交互 ====================

    private void Row_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        // 行内按钮（展开 / 复制）的 Tapped 也会冒泡到这一行：不挡掉就会 Click 翻一次、这里再翻一次
        if (TappedInsideButton(e.OriginalSource)) return;
        if (sender is FrameworkElement { Tag: LogItem item })
        {
            item.IsExpanded = !item.IsExpanded;
            e.Handled = true;
        }
    }

    private static bool TappedInsideButton(object? source)
    {
        for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase)
                return true;
        return false;
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LogItem item })
            item.IsExpanded = !item.IsExpanded;
    }

    private void Module_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LogItem item })
            Vm.ApplyModuleFilter(item.Module);
        ScrollToEnd();
    }

    private void Module_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LogItem item } && item.HasModule)
        {
            Vm.ApplyModuleFilter(item.Module);
            e.Handled = true;
            ScrollToEnd();
        }
    }

    private void ClearModule_Click(object sender, RoutedEventArgs e) => Vm.ClearModuleFilter();

    private void Clear_Click(object sender, RoutedEventArgs e) => Vm.Clear();

    private void JumpToEnd_Click(object sender, RoutedEventArgs e)
    {
        Vm.MarkAtBottom(true);
        ScrollToEnd();
    }

    private void CopyOne_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LogItem item }) return;
        Vm.ShowToast(CopyToClipboard(item.ToPlainText())
            ? "已复制这一条"
            : "复制失败：剪贴板被占用，请重试");
    }

    private void CopyAll_Click(object sender, RoutedEventArgs e)
    {
        var text = Vm.Snapshot();
        if (text.Length == 0)
        {
            Vm.ShowToast("当前没有可复制的日志");
            return;
        }
        Vm.ShowToast(CopyToClipboard(text)
            ? $"已复制 {Vm.Lines.Count} 条日志"
            : "复制失败：剪贴板被占用，请重试");
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = Vm.Snapshot();
            if (text.Length == 0)
            {
                Vm.ShowToast("当前没有可导出的日志");
                return;
            }
            // 让用户自己选位置：之前默默写进 %LOCALAPPDATA%\Chorus\logs，
            // 提示一闪而过根本找不到文件
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedFileName = $"chorus-{DateTime.Now:yyyyMMdd-HHmmss}",
                DefaultFileExtension = ".log",
            };
            picker.FileTypeChoices.Add("日志文件", [".log", ".txt"]);
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(AppServices.MainWindow!));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await File.WriteAllTextAsync(
                file.Path, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Vm.ShowToast($"已导出到 {file.Path}");
        }
        catch (Exception ex)
        {
            Vm.ShowToast("导出失败：" + ex.Message);
        }
    }

    private static bool CopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            // 不 Flush 的话内容归本进程所有，应用一关/切走粘贴就没了
            Clipboard.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
