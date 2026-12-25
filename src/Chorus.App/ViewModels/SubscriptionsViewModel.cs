using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Chorus.App.Services;
using Chorus.Core;
using Chorus.Core.Configuration;
using Chorus.Core.Models;

namespace Chorus.App.ViewModels;

/// <summary>
/// 订阅页的 ViewModel（布局与处理逻辑参考 Bettbox 的「配置」列表）：
/// 每个订阅是一张卡片，卡片上直接给出「上次更新时间 / 节点数 / 策略组数 / 失败原因」，
/// 单条更新与全部更新都走同一套流程——拉取 → 解析 → 落盘 → 核心在跑就按新配置重启。
/// </summary>
public partial class SubscriptionsViewModel : ObservableObject
{
    /// <summary>订阅卡片列表（整体替换的快照，避免共享 ObservableCollection 在页面卸载后被改动）。</summary>
    [ObservableProperty] private IReadOnlyList<SubscriptionItemViewModel> _items = [];

    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newUrl = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _manualNodeCount;
    [ObservableProperty] private int _subscriptionNodeCount;
    [ObservableProperty] private int _totalNodeCount;
    [ObservableProperty] private int _groupCount;
    [ObservableProperty] private bool _hasMessage;
    [ObservableProperty] private string _messageTitle = "";
    [ObservableProperty] private string _messageText = "";
    [ObservableProperty] private InfoBarSeverity _messageSeverity = InfoBarSeverity.Informational;

    /// <summary>正在更新的订阅个数（用于顶部「全部更新」按钮的进度与禁用）。</summary>
    [ObservableProperty] private int _updatingCount;

    /// <summary>
    /// 更新订阅时只走直连、不经核心代理。
    /// 打开后下载不依赖正在运行的配置，订阅站可直连时也更稳。
    /// </summary>
    [ObservableProperty] private bool _directUpdate;

    public string DirectUpdateHint => "开启后订阅请求只走直连，不再经核心代理（不依赖当前运行的配置）。";

    [ObservableProperty] private bool _autoUpdate;
    [ObservableProperty] private int _autoUpdateIntervalIndex;
    [ObservableProperty] private string _autoUpdateStatus = "本次启动尚未执行自动更新，历史更新结果见订阅卡片。";
    private DispatcherQueueTimer? _autoUpdateTimer;
    private CancellationTokenSource? _autoUpdateCancellation;

    public string AutoUpdateScheduleText
    {
        get
        {
            if (!AutoUpdate) return "自动更新已关闭";
            var entries = AppServices.Settings.Subscriptions;
            if (entries.Count == 0) return "添加订阅后将按周期自动更新";
            var now = DateTimeOffset.Now;
            var next = entries.Min(s => SubscriptionUpdateSchedule.NextAttemptAt(
                s, AppServices.Settings.SubscriptionUpdateIntervalHours, now));
            return next <= now ? "已有订阅到期，将在空闲时自动更新"
                : $"下次更新到期：{next.LocalDateTime:MM-dd HH:mm}（每分钟检查，空闲时更新）";
        }
    }

    public void StartAutomaticUpdates()
    {
        if (_autoUpdateTimer is not null) return;
        _autoUpdateTimer = Ui.Queue!.CreateTimer();
        _autoUpdateTimer.Interval = TimeSpan.FromMinutes(1);
        _autoUpdateTimer.Tick += AutoUpdateTimer_Tick;
        _autoUpdateTimer.Start();
        _ = UpdateDueAsync();
    }

    public void StopAutomaticUpdates()
    {
        if (_autoUpdateTimer is not null)
        {
            _autoUpdateTimer.Stop();
            _autoUpdateTimer.Tick -= AutoUpdateTimer_Tick;
            _autoUpdateTimer = null;
        }
        _autoUpdateCancellation?.Cancel();
    }

    private async void AutoUpdateTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        // 每分钟过一次：即使这一轮没有订阅到期，「还有 N 天到期」也要跟着当天时间走
        RaiseUsageAlert();
        await UpdateDueAsync();
    }

    partial void OnAutoUpdateChanged(bool value)
    {
        AppServices.Settings.SubscriptionAutoUpdate = value;
        AppServices.Store.Save(AppServices.Settings);
        if (!value) _autoUpdateCancellation?.Cancel();
        OnPropertyChanged(nameof(AutoUpdateScheduleText));
        if (value && _autoUpdateTimer is not null) _ = UpdateDueAsync();
    }

    partial void OnAutoUpdateIntervalIndexChanged(int value)
    {
        if (value < 0 || value >= SubscriptionUpdateSchedule.Intervals.Count) return;
        AppServices.Settings.SubscriptionUpdateIntervalHours = SubscriptionUpdateSchedule.Intervals[value];
        AppServices.Store.Save(AppServices.Settings);
        OnPropertyChanged(nameof(AutoUpdateScheduleText));
    }

    private async Task UpdateDueAsync()
    {
        if (IsBusy || !AutoUpdate) return;
        using var cancellation = new CancellationTokenSource();
        _autoUpdateCancellation = cancellation;
        try
        {
            OnPropertyChanged(nameof(AutoUpdateScheduleText));
            var now = DateTimeOffset.Now;
            var items = AppServices.Settings.Subscriptions
                .Where(s => SubscriptionUpdateSchedule.IsDue(AppServices.Settings, s, now))
                .Select(s => Items.FirstOrDefault(i => ReferenceEquals(i.Entry, s))
                    ?? new SubscriptionItemViewModel(s, IsActive(s)))
                .ToList();
            if (items.Count > 0) await UpdateItemsAsync(items, true, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            AutoUpdateStatus = "自动更新已取消；已完成的更新已保存，正在使用的配置未被自动重启。";
        }
        catch (Exception)
        {
            AutoUpdateStatus = "自动更新未完成，请检查配置目录是否可写或手动重试。";
        }
        finally
        {
            _autoUpdateCancellation = null;
            OnPropertyChanged(nameof(AutoUpdateScheduleText));
        }
    }

    /// <summary>提示条几秒后自己收掉（Bettbox 的 toast 也是这个行为）。</summary>
    private readonly AutoHide _messageHide;

    public SubscriptionsViewModel()
    {
        _directUpdate = AppServices.Settings.SubscriptionDirectUpdate;
        _autoUpdate = AppServices.Settings.SubscriptionAutoUpdate;
        _autoUpdateIntervalIndex = SubscriptionUpdateSchedule.Intervals.ToList().IndexOf(
            SubscriptionUpdateSchedule.NormalizeInterval(AppServices.Settings.SubscriptionUpdateIntervalHours));
        _messageHide = new AutoHide(ClearMessage);
        _usageAlertHide = new AutoHide(HideUsageAlert);
        Reload();
    }

    partial void OnDirectUpdateChanged(bool value)
    {
        if (AppServices.Settings.SubscriptionDirectUpdate == value) return;
        AppServices.Settings.SubscriptionDirectUpdate = value;
        AppServices.Subscriptions.DirectOnly = value;
        AppServices.Store.Save(AppServices.Settings);
    }

    // ---------- 顶部摘要 ----------
    public string SummaryText
    {
        get
        {
            var active = AppServices.Settings.ActiveSubscription();
            var source = active is null
                ? (Items.Count == 0 ? "还没有订阅" : "未选择配置（全部订阅合并生效）")
                : $"当前使用「{active.Name}」";
            return $"{source} · 生效 {TotalNodeCount} 个节点（手动 {ManualNodeCount}）· {GroupCount} 个策略组"
                 + $" · 共 {Items.Count} 份配置";
        }
    }

    /// <summary>只有订阅多于一份时，「点击卡片切换」才有意义。</summary>
    public string ActiveHintText => Items.Count > 1
        ? "点卡片空白处切换当前配置；右侧「更新」只刷新内容，不会切换配置。"
        : "同一时刻只有一份配置生效：点右侧「更新」刷新，点卡片可把它设为当前使用的配置。";

    /// <summary>
    /// 到期/流量提醒：只在真的有问题时才出现，几秒后自己收掉——
    /// 长期挂在页顶的红字没人会读，但更新完那一下看到就够了（细节一直在订阅卡片上）。
    /// </summary>
    public string UsageAlertText
    {
        get
        {
            var now = DateTimeOffset.Now;
            var lines = new List<string>();
            foreach (var entry in AppServices.Settings.Subscriptions)
            {
                if (entry.Usage?.AlertText(now) is { Length: > 0 } alert)
                    lines.Add($"「{entry.Name}」{alert}");
            }
            return lines.Count == 0 ? "" : "用量提醒：" + string.Join("；", lines);
        }
    }

    /// <summary>提醒条当前是否显示（<see cref="RaiseUsageAlert"/> 负责弹出与收起）。</summary>
    [ObservableProperty] private Visibility _usageAlertVisibility = Visibility.Collapsed;

    /// <summary>最近一次已经弹给用户看过的提醒文案：同样的内容不重复打扰。</summary>
    private string _usageAlertSeen = "";

    private readonly AutoHide _usageAlertHide;

    /// <summary>有任何一份订阅已经到期/用完时整条提醒转红，否则保持橙色。</summary>
    public Brush UsageAlertBrush => AppServices.Settings.Subscriptions.Any(s =>
        s.Usage?.Level(DateTimeOffset.Now) == SubscriptionUsageLevel.Critical)
        ? AlertBrush
        : NoticeBrush;

    private static readonly SolidColorBrush NoticeBrush = new(Windows.UI.Color.FromArgb(0xFF, 0xD1, 0x8A, 0x2B));
    private static readonly SolidColorBrush AlertBrush = new(Windows.UI.Color.FromArgb(0xFF, 0xD1, 0x34, 0x38));

    /// <summary>
    /// 有新提醒就弹一次并起倒计时；文案没变则维持现状（可能正在显示，也可能已经收起来了）。
    /// </summary>
    private void RaiseUsageAlert()
    {
        OnPropertyChanged(nameof(UsageAlertText));
        OnPropertyChanged(nameof(UsageAlertBrush));
        var text = UsageAlertText;
        if (text.Length == 0)
        {
            _usageAlertHide.Cancel();
            _usageAlertSeen = "";
            UsageAlertVisibility = Visibility.Collapsed;
            return;
        }
        if (text == _usageAlertSeen) return;
        _usageAlertSeen = text;
        UsageAlertVisibility = Visibility.Visible;
        _usageAlertHide.Schedule(AutoHide.WarnDelay);
    }

    private void HideUsageAlert() => UsageAlertVisibility = Visibility.Collapsed;

    /// <summary>
    /// 进入订阅页时调用：启动那会儿用户还在仪表盘，那条提醒不该算「已经看过」，
    /// 所以每次进页面都重新弹一次，同样几秒后自己收掉。
    /// </summary>
    public void ShowUsageAlert()
    {
        _usageAlertSeen = "";
        RaiseUsageAlert();
    }

    public Visibility EmptyVisibility => Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ListVisibility => Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string UpdateAllText => IsBusy ? "处理中…" : "全部更新";
    public bool CanUpdateAll => !IsBusy && Items.Count > 0;
    public bool CanEditSubscriptions => !IsBusy;

    /// <summary>顶部按钮里的进度环是否可见。</summary>
    public Visibility BusyVisibility => IsBusy ? Visibility.Visible : Visibility.Collapsed;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(CanUpdateAll));
        OnPropertyChanged(nameof(CanEditSubscriptions));
        OnPropertyChanged(nameof(BusyVisibility));
    }

    partial void OnTotalNodeCountChanged(int value) => OnPropertyChanged(nameof(SummaryText));
    partial void OnSubscriptionNodeCountChanged(int value) => OnPropertyChanged(nameof(SummaryText));
    partial void OnManualNodeCountChanged(int value) => OnPropertyChanged(nameof(SummaryText));
    partial void OnGroupCountChanged(int value) => OnPropertyChanged(nameof(SummaryText));

    partial void OnUpdatingCountChanged(int value) => UpdateAllButtonState();

    partial void OnItemsChanged(IReadOnlyList<SubscriptionItemViewModel> value)
    {
        OnPropertyChanged(nameof(EmptyVisibility));
        OnPropertyChanged(nameof(ListVisibility));
        OnPropertyChanged(nameof(SummaryText));
        UpdateAllButtonState();
    }

    /// <summary>从设置重建列表（增删改后调用）。</summary>
    public void Reload()
    {
        Ui.Post(() =>
        {
            if (IsBusy) return;
            OnPropertyChanged(nameof(AutoUpdateScheduleText));
            // 切换/删除订阅后保证「当前使用」仍指向存在的条目
            AppServices.Settings.EnsureActiveSubscription();

            Items = AppServices.Settings.Subscriptions
                .Select(entry => new SubscriptionItemViewModel(entry, IsActive(entry)))
                .ToList();
            ManualNodeCount = AppServices.Settings.Profile.Nodes.Count;
            SubscriptionNodeCount = AppServices.Settings.EffectiveSubscriptions().Sum(s => s.Nodes.Count);
            TotalNodeCount = AppServices.Settings.EffectiveNodes().Count;
            GroupCount = AppServices.Settings.EffectiveGroups().Count;
            OnPropertyChanged(nameof(EmptyVisibility));
            OnPropertyChanged(nameof(ListVisibility));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(ActiveHintText));
            RaiseUsageAlert();
            UpdateAllButtonState();
        });
    }

    private static bool IsActive(SubscriptionEntry entry) =>
        string.Equals(AppServices.Settings.ActiveSubscription()?.Url, entry.Url, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 把某份订阅设为「当前使用的配置」（Bettbox 里点 profile 卡片就是这件事）。
    /// 只有它解析出的节点/策略组/路由规则参与生成配置；核心在跑就立刻按新配置重启。
    /// </summary>
    public async Task SetActiveAsync(SubscriptionItemViewModel item)
    {
        if (IsBusy || item.IsActive) return;

        AppServices.Settings.ActiveSubscriptionUrl = item.Entry.Url;
        AppServices.Store.Save(AppServices.Settings);
        Reload();

        IsBusy = true;
        try
        {
            var (_, note) = await ApplyAsync();
            var count = item.Entry.Nodes.Count == 0
                ? "（还没有导入节点，点「更新」拉一次）"
                : $"：{item.Entry.Nodes.Count} 个节点、{item.Entry.Groups.Count} 个策略组、"
                  + $"{(string.IsNullOrWhiteSpace(item.Entry.RouteJson) ? "无订阅路由" : "含订阅路由规则")}";
            Show("已切换配置", $"当前使用「{item.Name}」{count}。{note}", InfoBarSeverity.Success);
        }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    private void UpdateAllButtonState()
    {
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(CanUpdateAll));
    }

    /// <summary>clash:// 深链导入：填入名称/链接后走普通添加流程。</summary>
    public async Task AddFromDeepLinkAsync(string url, string? name)
    {
        NewUrl = url;
        NewName = name ?? "";
        await AddAsync();
    }

    public async Task AddAsync()
    {
        if (IsBusy) return;
        var url = NewUrl.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Show("错误", "订阅链接必须以 http:// 或 https:// 开头", InfoBarSeverity.Error);
            return;
        }
        if (AppServices.Settings.Subscriptions.Any(s =>
                string.Equals(s.Url, url, StringComparison.OrdinalIgnoreCase)))
        {
            Show("错误", "该订阅链接已存在", InfoBarSeverity.Error);
            return;
        }

        var name = NewName.Trim();
        var entry = new SubscriptionEntry
        {
            Name = name.Length > 0 ? name : SubscriptionEntryConverter.DefaultName(url),
            Url = url,
        };
        AppServices.Settings.Subscriptions.Add(entry);

        IsBusy = true;
        try
        {
            // 添加订阅不切换「当前使用的配置」：用户往往只是先存着，
            // 要切过去点卡片即可。只有还没有任何配置时才把它设为当前。
            var active = AppServices.Settings.ActiveSubscription();
            var firstConfig = active is null;
            var (ok, message) = await UpdateEntryAsync(entry);
            if (firstConfig && ok) AppServices.Settings.ActiveSubscriptionUrl = entry.Url;
            AppServices.Store.Save(AppServices.Settings);
            NewName = "";
            NewUrl = "";
            var (applyOk, note) = !ok ? (true, "")
                : firstConfig ? await ApplyAsync()
                : (true, $"当前使用的仍是「{active!.Name}」，点卡片可切换到新订阅。");
            Show(
                ok ? "添加成功" : "添加成功但更新失败",
                ok ? $"「{entry.Name}」已添加，解析到 {entry.Nodes.Count} 个节点、{entry.Groups.Count} 个策略组。{Join(message, note)}"
                   : $"「{entry.Name}」已添加，但更新失败：{message}",
                ok ? (applyOk ? InfoBarSeverity.Success : InfoBarSeverity.Warning) : InfoBarSeverity.Warning);
        }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    /// <summary>弹窗面板保存后修改订阅（名称/链接），并立即重新拉取。</summary>
    public async Task EditAsync(SubscriptionItemViewModel item, string name, string url)
    {
        if (IsBusy) return;
        url = url.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Show("错误", "订阅链接必须以 http:// 或 https:// 开头", InfoBarSeverity.Error);
            return;
        }
        if (AppServices.Settings.Subscriptions.Any(s =>
                !ReferenceEquals(s, item.Entry)
                && string.Equals(s.Url, url, StringComparison.OrdinalIgnoreCase)))
        {
            Show("错误", "该订阅链接已存在", InfoBarSeverity.Error);
            return;
        }

        var trimmed = name.Trim();
        item.Entry.Name = trimmed.Length > 0 ? trimmed : SubscriptionEntryConverter.DefaultName(url);
        // 当前使用的订阅是用 Url 认的，改了链接要跟着改指向
        var wasActive = item.IsActive;
        item.Entry.Url = url;
        if (wasActive) AppServices.Settings.ActiveSubscriptionUrl = url;
        Reload();

        IsBusy = true;
        try
        {
            var (ok, message) = await UpdateEntryAsync(item.Entry);
            AppServices.Store.Save(AppServices.Settings);
            var (applyOk, note) = !ok ? (true, "")
                : wasActive ? await ApplyAsync()
                : (true, "该订阅当前未使用，保存不影响正在运行的配置。");
            Show(
                ok ? "保存成功" : "保存成功但更新失败",
                ok ? $"「{item.Entry.Name}」：{item.Entry.Nodes.Count} 个节点、{item.Entry.Groups.Count} 个策略组。{Join(message, note)}"
                   : $"「{item.Entry.Name}」已保存，但更新失败：{message}",
                ok ? (applyOk ? InfoBarSeverity.Success : InfoBarSeverity.Warning) : InfoBarSeverity.Warning);
        }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    public async Task UpdateAsync(SubscriptionItemViewModel item)
    {
        if (IsBusy || item.IsUpdating || !AppServices.Settings.Subscriptions.Contains(item.Entry)) return;
        IsBusy = true;
        item.IsUpdating = true;
        UpdatingCount++;
        try
        {
            var (ok, message) = await UpdateEntryAsync(item.Entry);
            AppServices.Store.Save(AppServices.Settings);
            if (!ok)
            {
                Show("更新失败", $"「{item.Entry.Name}」更新失败：{message}", InfoBarSeverity.Error);
            }
            else
            {
                // 成功不再弹提示条：卡片上的「x 分钟前更新 · N 个节点 · M 个策略组」就是结果，
                // 每次都弹一条绿条只会打断操作。只有「核心重启失败」这种真问题才提示。
                ClearMessage();
                // 只有更新的是「当前使用」的那份才需要重启核心；更新别人不该打断正在跑的代理
                if (item.IsActive)
                {
                    var (applyOk, note) = await ApplyAsync();
                    if (!applyOk) Show("已更新，但重启核心失败", note, InfoBarSeverity.Warning);
                }
            }
        }
        finally
        {
            item.IsUpdating = false;
            UpdatingCount--;
            IsBusy = false;
            Reload();
        }
    }

    public Task UpdateAllAsync() => UpdateItemsAsync(Items.ToList(), false);

    private async Task UpdateItemsAsync(IReadOnlyList<SubscriptionItemViewModel> items, bool automatic,
        CancellationToken ct = default)
    {
        if (IsBusy) return;
        if (items.Count == 0)
        {
            if (!automatic) Show("提示", "还没有添加任何订阅", InfoBarSeverity.Informational);
            return;
        }

        IsBusy = true;
        try
        {
            var okCount = 0;
            var activeUpdated = false;
            var failures = new List<string>();
            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                item.IsUpdating = true;
                UpdatingCount++;
                if (automatic) AutoUpdateStatus = $"正在自动更新 {okCount + failures.Count + 1}/{items.Count}…";
                try
                {
                    var (ok, message) = await UpdateEntryAsync(item.Entry, ct);
                    if (ok)
                    {
                        okCount++;
                        if (AppServices.Settings.EffectiveSubscriptions().Contains(item.Entry)) activeUpdated = true;
                    }
                    else
                    {
                        failures.Add($"{item.Entry.Name}：{message}");
                    }
                    AppServices.Store.Save(AppServices.Settings);
                }
                finally
                {
                    item.IsUpdating = false;
                    UpdatingCount--;
                }
            }

            if (automatic)
            {
                var note = activeUpdated && AppServices.Runner.IsRunning
                    ? "新配置已保存，手动重启核心后生效（未中断当前连接）。"
                    : "已保存的配置将在下次启动核心时生效。";
                AutoUpdateStatus = $"{DateTime.Now:MM-dd HH:mm} 自动更新：成功 {okCount}，失败 {failures.Count}。"
                    + (okCount > 0 ? note : "已保留原配置。")
                    + (failures.Count > 0 ? "失败原因见订阅卡片，将在所选周期后重试。" : "");
                return;
            }

            var (applyOk, applyNote) = activeUpdated ? await ApplyAsync() : (true, "");
            if (failures.Count > 0)
            {
                Show(okCount == 0 ? "更新失败" : "部分更新失败",
                    $"成功 {okCount} 个，失败 {failures.Count} 个。首个错误：{failures[0]} {applyNote}",
                    InfoBarSeverity.Warning);
            }
            else if (!applyOk)
            {
                Show("已更新，但重启核心失败", applyNote, InfoBarSeverity.Warning);
            }
            else
            {
                ClearMessage();
            }
        }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    /// <summary>
    /// 删除订阅。删掉的正好是「当前使用」的那份时，自动切到剩下的第一份并让核心按新配置重启，
    /// 否则策略组页会一直显示已经删掉的配置。
    /// </summary>
    public async Task RemoveAsync(SubscriptionItemViewModel item)
    {
        if (IsBusy) return;
        var wasActive = item.IsActive;
        AppServices.Settings.Subscriptions.Remove(item.Entry);
        AppServices.Store.Save(AppServices.Settings);
        Reload();

        var next = AppServices.Settings.ActiveSubscription();
        if (!wasActive)
        {
            Show("已删除", $"订阅「{item.Name}」已删除。核心正在运行时点「全部更新」或手动重启核心后生效。",
                InfoBarSeverity.Informational);
            return;
        }

        IsBusy = true;
        try
        {
            var (_, note) = next is null
                ? (true, "现在没有任何订阅，只剩手动节点参与生成配置。")
                : (true, $"现在使用「{next.Name}」。{(await ApplyAsync()).Note}");
            Show("已删除", $"「{item.Name}」是当前使用的配置，已删除。{note}", InfoBarSeverity.Informational);
        }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    /// <summary>下载并解析单个订阅，写回 Entry。返回 (是否成功, 提示信息)。</summary>
    private static async Task<(bool Ok, string Message)> UpdateEntryAsync(SubscriptionEntry entry,
        CancellationToken ct = default)
    {
        var previous = (entry.Nodes, entry.Groups, entry.RouteJson, entry.DnsJson, entry.ProvidersJson, entry.ExtraTopLevelJson);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            ct.ThrowIfCancellationRequested();
            entry.LastUpdateAttempt = DateTimeOffset.Now;
            AppServices.Store.Save(AppServices.Settings);
            var (nodes, groups, routing, errors, usage) = await AppServices.Subscriptions.ImportFullAsync(entry.Url, timeout.Token);
            // 用量是服务端对「这次拉取」的说明，和配置能不能用无关：
            // 即使随后的配置检查没过，这份额度信息仍然是真的，照样记下。
            // 服务端这次没给响应头就保留上一次的，别把用户已经看到的额度抹掉。
            if (usage is not null) entry.Usage = usage;

            var candidate = new SubscriptionEntry
            {
                Name = entry.Name,
                Url = entry.Url,
                Nodes = nodes,
                Groups = groups,
                RouteJson = routing?.RouteJson,
                DnsJson = routing?.DnsJson,
                ProvidersJson = routing?.ProvidersJson,
                ExtraTopLevelJson = routing?.ExtraTopLevelJson,
            };

            // sing-box 自带 check 子命令：把这份订阅当作当前配置渲染一遍再校验，
            // 不需要额外组件、不启动核心、不占端口
            var report = await RunCheckAsync(candidate, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            ApplyCheckReport(entry, report);
            if (report.Failed)
            {
                entry.Nodes = previous.Nodes;
                entry.Groups = previous.Groups;
                entry.RouteJson = previous.RouteJson;
                entry.DnsJson = previous.DnsJson;
                entry.ProvidersJson = previous.ProvidersJson;
                entry.ExtraTopLevelJson = previous.ExtraTopLevelJson;
                entry.LastError = "新配置未通过检查，已保留上一份可用配置。";
                return (false, entry.LastError + "（" + report.Error + "）");
            }

            entry.Nodes = nodes;
            entry.Groups = groups;
            // 订阅自带的 route/dns 要跟着存下来：它们既决定规则页显示什么，
            // 也决定生成配置时能不能把规则集合并进去
            entry.RouteJson = routing?.RouteJson;
            entry.DnsJson = routing?.DnsJson;
            entry.ProvidersJson = routing?.ProvidersJson;
            entry.ExtraTopLevelJson = routing?.ExtraTopLevelJson;
            entry.LastUpdated = DateTimeOffset.Now;
            entry.LastError = errors.Count > 0 ? errors[0] : null;
            var detail = AppServices.Subscriptions.LastFetchDetail;
            var routingNote = routing?.HasAny == true ? "（含订阅路由规则）" : "";
            var checkNote = report.Status == ConfigCheckStatus.Skipped
                ? "（未找到核心，已跳过配置检查）"
                : "";
            var parts = new[] { detail ?? "", checkNote, routingNote }.Where(p => p.Length > 0).ToArray();
            return (true, string.Join(" ", parts));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            entry.LastError = "更新超时，已保留上一份可用配置。";
            return (false, entry.LastError);
        }
        catch (Exception ex)
        {
            entry.LastError = ex.Message;
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 手动检查一份订阅的配置：只做静态校验（sing-box check），不更新、不重启核心。
    /// </summary>
    public async Task CheckAsync(SubscriptionItemViewModel item)
    {
        if (item.IsUpdating || IsBusy || !AppServices.Settings.Subscriptions.Contains(item.Entry)) return;
        IsBusy = true;
        item.IsUpdating = true;
        UpdatingCount++;
        try
        {
            var report = await RunCheckAsync(item.Entry);
            ApplyCheckReport(item.Entry, report);
            AppServices.Store.Save(AppServices.Settings);
            Show(
                report.Status switch
                {
                    ConfigCheckStatus.Passed => "配置检查通过",
                    ConfigCheckStatus.Skipped => "未执行配置检查",
                    _ => "配置检查未通过",
                },
                report.Describe(),
                report.Status switch
                {
                    ConfigCheckStatus.Passed => InfoBarSeverity.Success,
                    ConfigCheckStatus.Skipped => InfoBarSeverity.Informational,
                    _ => InfoBarSeverity.Error,
                });
        }
        finally
        {
            item.IsUpdating = false;
            UpdatingCount--;
            IsBusy = false;
            Reload();
        }
    }

    /// <summary>用核心路径组一个检查器；机器上没有 sing-box.exe 时返回 null（记为跳过）。</summary>
    private static Func<string, Task>? CreateChecker(CancellationToken ct)
    {
        var corePath = AppServices.ResolveCorePath();
        if (!File.Exists(corePath)) return null;
        return async path =>
        {
            using var checker = new SingBoxCoreManager { CorePath = corePath };
            await checker.CheckAsync(path, ct);
        };
    }

    private static Task<ConfigCheckReport> RunCheckAsync(SubscriptionEntry entry, CancellationToken ct = default) =>
        SubscriptionCheck.RunAsync(AppServices.Settings, entry, CreateChecker(ct), ct);

    private static void ApplyCheckReport(SubscriptionEntry entry, ConfigCheckReport report)
    {
        entry.LastCheckedAt = DateTimeOffset.Now;
        entry.LastCheckSummary = report.Summary;
        entry.LastCheckOk = report.Status switch
        {
            ConfigCheckStatus.Passed => true,
            ConfigCheckStatus.Failed => false,
            _ => null, // 跳过：不谎报通过
        };
        entry.LastCheckError = report.Failed ? report.Error : null;
    }

    /// <summary>
    /// 订阅数据变化后让新配置真正生效：核心在运行时按新配置重启（否则策略组页读到的
    /// 仍是旧配置，看起来就像「策略组没加载」）；核心未运行时提示启动后生效。
    /// </summary>
    private static async Task<(bool Ok, string Note)> ApplyAsync()
    {
        if (!AppServices.Runner.IsRunning)
        {
            // 核心没跑也要让策略组页换成新配置的组（只读），否则看起来像没切换
            _ = AppServices.ProxiesVm.RefreshAsync();
            return (true, "启动核心后生效。");
        }
        try
        {
            await AppServices.Runner.StopAsync();
            await AppServices.Runner.StartAsync();
            _ = AppServices.ProxiesVm.RefreshAsync();
            return (true, "核心已按新配置重启。");
        }
        catch (Exception ex)
        {
            return (false, $"自动重启核心失败（{ex.Message}），请手动重启核心。");
        }
    }

    /// <summary>把若干条提示拼接成一句（跳过空项），避免文案里出现多余空格或空括号。</summary>
    private static string Join(params string?[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private void Show(string title, string text, InfoBarSeverity severity)
    {
        MessageTitle = title;
        MessageText = text;
        MessageSeverity = severity;
        HasMessage = true;
        _messageHide.Schedule(severity switch
        {
            InfoBarSeverity.Error => AutoHide.LongDelay,
            InfoBarSeverity.Warning => AutoHide.WarnDelay,
            _ => AutoHide.ShortDelay,
        });
    }

    /// <summary>手动关闭提示条（也算取消倒计时）。</summary>
    public void DismissMessage() => ClearMessage();

    /// <summary>收起提示条。更新成功不再提示，顺手把上一次残留的成功/信息条也收掉。</summary>
    private void ClearMessage()
    {
        _messageHide.Cancel();
        if (!HasMessage) return;
        HasMessage = false;
        MessageTitle = "";
        MessageText = "";
    }
}

/// <summary>列表中单个订阅的卡片数据（Bettbox 配置卡片的信息密度：状态一行说清）。</summary>
public partial class SubscriptionItemViewModel : ObservableObject
{
    private static readonly SolidColorBrush OkBrush = new(Windows.UI.Color.FromArgb(0xFF, 0x3B, 0xA5, 0x5D));
    private static readonly SolidColorBrush OkBgBrush = new(Windows.UI.Color.FromArgb(0x1F, 0x3B, 0xA5, 0x5D));
    private static readonly SolidColorBrush WarnBrush = new(Windows.UI.Color.FromArgb(0xFF, 0xD1, 0x8A, 0x2B));
    private static readonly SolidColorBrush WarnBgBrush = new(Windows.UI.Color.FromArgb(0x1F, 0xD1, 0x8A, 0x2B));
    private static readonly SolidColorBrush ErrorBrush = new(Windows.UI.Color.FromArgb(0xFF, 0xD1, 0x34, 0x38));
    private static readonly SolidColorBrush ErrorBgBrush = new(Windows.UI.Color.FromArgb(0x1F, 0xD1, 0x34, 0x38));

    public SubscriptionEntry Entry { get; }

    [ObservableProperty] private bool _isUpdating;

    /// <summary>是否是「当前使用的配置」（同一时刻只有一份生效）。</summary>
    [ObservableProperty] private bool _isActive;

    public string Name => Entry.Name;
    public string Url => Entry.Url;

    /// <summary>订阅名首字符，用作卡片图标。</summary>
    public string IconLetter => Name.Length == 0 ? "?" : Name[..1];

    /// <summary>只显示主机名，卡片上比整条链接更易读。</summary>
    public string Host
    {
        get
        {
            try
            {
                var uri = new Uri(Entry.Url);
                return uri.Host + (uri.AbsolutePath is "/" or "" ? "" : uri.AbsolutePath);
            }
            catch
            {
                return Entry.Url;
            }
        }
    }

    public string CountText => $"{Entry.Nodes.Count} 个节点 · {Entry.Groups.Count} 个策略组";

    public bool HasError => Entry.LastError is { Length: > 0 };

    /// <summary>状态徽标：更新失败 / 已更新 / 未更新。</summary>
    public string BadgeText => HasError ? "失败" : Entry.LastUpdated is null ? "未更新" : "已导入";

    public Brush BadgeBrush => HasError ? ErrorBrush : Entry.LastUpdated is null ? WarnBrush : OkBrush;
    public Brush BadgeBackground => HasError ? ErrorBgBrush : Entry.LastUpdated is null ? WarnBgBrush : OkBgBrush;

    /// <summary>上次更新时间（相对描述，Bettbox 卡片上也是这种「x 分钟前」）。</summary>
    public string UpdatedText
    {
        get
        {
            if (Entry.LastUpdated is not { } updated) return "尚未更新";
            var local = updated.LocalDateTime;
            var delta = DateTimeOffset.Now - updated;
            var relative = delta.TotalMinutes switch
            {
                < 1 => "刚刚",
                < 60 => $"{(int)delta.TotalMinutes} 分钟前",
                < 60 * 24 => $"{(int)delta.TotalHours} 小时前",
                < 60 * 24 * 30 => $"{(int)delta.TotalDays} 天前",
                _ => local.ToString("yyyy-MM-dd"),
            };
            return $"{relative}更新（{local:MM-dd HH:mm}）";
        }
    }

    /// <summary>错误详情（有失败时显示在卡片下方）。</summary>
    public string ErrorText => HasError ? $"上次更新失败：{Entry.LastError}" : "";
    public Visibility ErrorVisibility => HasError ? Visibility.Visible : Visibility.Collapsed;

    // ---------- 配置检查（sing-box check） ----------

    /// <summary>是否检查过（跳过也算检查过，只是不算通过）。</summary>
    public bool HasCheck => Entry.LastCheckedAt is not null;

    public Visibility CheckVisibility => HasCheck ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>卡片上的检查结论：通过时给规模，失败时给原因。</summary>
    public string CheckText => Entry.LastCheckOk switch
    {
        true => $"配置检查通过 · {Entry.LastCheckSummary}（{CheckTimeText}）",
        false => $"配置检查未通过：{Entry.LastCheckError ?? "未知错误"}（{CheckTimeText}）",
        _ => $"已跳过配置检查（未找到 sing-box.exe）· {Entry.LastCheckSummary}（{CheckTimeText}）",
    };

    public Brush CheckBrush => Entry.LastCheckOk switch
    {
        true => OkBrush,
        false => ErrorBrush,
        _ => WarnBrush,
    };

    private string CheckTimeText => Entry.LastCheckedAt is { } at ? at.LocalDateTime.ToString("MM-dd HH:mm") : "";

    // ---------- 用量与到期（服务端在响应头里给了才显示，没给就完全不占位置） ----------

    public Visibility UsageVisibility => Entry.Usage is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>如「剩余 12.30 GB / 20.00 GB（已用 38%）· 23 天后到期（11-29）」。</summary>
    public string UsageText => Entry.Usage?.Describe(DateTimeOffset.Now) ?? "";

    public Brush UsageBrush => Entry.Usage?.Level(DateTimeOffset.Now) switch
    {
        SubscriptionUsageLevel.Critical => ErrorBrush,
        SubscriptionUsageLevel.Warning => WarnBrush,
        _ => OkBrush,
    };

    /// <summary>更新中时按钮换成进度环。</summary>
    public Visibility UpdateButtonVisibility => IsUpdating ? Visibility.Collapsed : Visibility.Visible;
    public Visibility BusyVisibility => IsUpdating ? Visibility.Visible : Visibility.Collapsed;
    public bool ButtonsEnabled => !IsUpdating;

    /// <summary>列表显示的状态：更新中优先。</summary>
    public string DisplayStatus => IsUpdating ? "正在更新…" : $"{UpdatedText} · {CountText}";

    // ---------- 选中态（Bettbox 的配置卡片：选中的那份有强调色描边与「使用中」标记） ----------
    public Visibility ActiveBadgeVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;
    public Brush CardStroke => IsActive ? ThemeBrushes.Accent : ThemeBrushes.CardStroke;
    public Thickness CardStrokeThickness => IsActive ? new Thickness(2) : new Thickness(1);
    public string ActiveTooltip => IsActive ? "当前使用的配置" : "点击设为当前使用的配置";

    public SubscriptionItemViewModel(SubscriptionEntry entry, bool isActive)
    {
        Entry = entry;
        _isActive = isActive;
    }

    partial void OnIsActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(ActiveBadgeVisibility));
        OnPropertyChanged(nameof(CardStroke));
        OnPropertyChanged(nameof(CardStrokeThickness));
        OnPropertyChanged(nameof(ActiveTooltip));
    }

    partial void OnIsUpdatingChanged(bool value)
    {
        OnPropertyChanged(nameof(DisplayStatus));
        OnPropertyChanged(nameof(UpdateButtonVisibility));
        OnPropertyChanged(nameof(BusyVisibility));
        OnPropertyChanged(nameof(ButtonsEnabled));
    }
}
