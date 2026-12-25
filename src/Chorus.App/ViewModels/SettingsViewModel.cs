using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Chorus.App.Services;
using Chorus.Core;
using Chorus.Core.Interop;
using Chorus.Core.Models;
using Chorus.Core.Net;
using Chorus.Core.Parsing;

namespace Chorus.App.ViewModels;

/// <summary>
/// 设置页的 ViewModel（排布与交互参考 Bettbox 的设置页）：
/// 分组卡片 + 行式条目，**每项改动立即落盘**，所以没有「保存设置」按钮；
/// 端口 / User-Agent 这类文本项点整行弹对话框输入，校验通过才写盘。
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    [ObservableProperty] private int _mixedPort = 7897;
    [ObservableProperty] private int _clashApiPort = 9090;
    [ObservableProperty] private bool _enableTun;
    [ObservableProperty] private bool _enableSystemProxy;
    [ObservableProperty] private bool _allowLan;
    [ObservableProperty] private bool _closeToTray = true;
    [ObservableProperty] private bool _autoStartEnabled;
    [ObservableProperty] private string _logLevel = "info";
    [ObservableProperty] private string _subscriptionUserAgent = SubscriptionService.DefaultUserAgent;
    [ObservableProperty] private bool _applySubscriptionRouting = true;
    [ObservableProperty] private bool _ruleSetDownloadViaProxy;
    [ObservableProperty] private bool _enableIPv6 = true;
    [ObservableProperty] private string _theme = "system";
    [ObservableProperty] private string _language = "system";
    [ObservableProperty] private string _shareLinks = "";
    [ObservableProperty] private int _manualNodeCount;
    [ObservableProperty] private bool _hasMessage;
    [ObservableProperty] private string _messageTitle = "";
    [ObservableProperty] private string _messageText = "";
    [ObservableProperty] private InfoBarSeverity _messageSeverity = InfoBarSeverity.Informational;

    /// <summary>回填设置或失败回弹时压住 setter 里的写盘/生效逻辑。</summary>
    private bool _suppress;

    private readonly AutoHide _messageHide;

    /// <summary>页面底部的版本号：应用取发布时注入的版本（git tag），核心取 sing-box 自报版本。</summary>
    [ObservableProperty] private string _appVersion = AppInfo.Version;
    [ObservableProperty] private string _coreVersionText = "";

    // ---- 出口 IP 归属地的 GeoIP 段表（设置页「GeoIP 数据」分组）----

    /// <summary>自动更新开关：开着时超过 30 天没更新就自动拉一次。</summary>
    [ObservableProperty] private bool _geoIpAutoUpdate = true;

    /// <summary>正在下载/写入段表：压住重复点击。</summary>
    [ObservableProperty] private bool _geoIpBusy;

    public string[] LogLevels { get; } = ["debug", "info", "warn", "error"];

    /// <summary>常见订阅 UA：转换服务按 UA 决定返回 sing-box JSON 还是 Clash YAML。</summary>
    public string[] UserAgents { get; } =
    [
        SubscriptionService.DefaultUserAgent,
        "clash-verge/v2.0.0",
        "clash.meta",
        "ClashforWindows/0.20.39",
        "v2rayN/6.31",
        "Shadowrocket/2.2.9",
    ];

    public string MixedPortLabel => MixedPort.ToString();
    public string ClashApiPortLabel => ClashApiPort.ToString();
    public string ManualNodeSummary => ManualNodeCount == 0 ? "未添加" : $"{ManualNodeCount} 个";
    public string UserAgentLabel => string.IsNullOrWhiteSpace(SubscriptionUserAgent)
        ? SubscriptionService.DefaultUserAgent
        : SubscriptionUserAgent;

    /// <summary>主题下拉的可选项（界面用中文名显示，存的是代码）。</summary>
    public IReadOnlyList<string> ThemeOptions { get; } = ThemeService.Options;

    /// <summary>语言下拉的可选项。</summary>
    public IReadOnlyList<string> LanguageOptions { get; } = Loc.Options;

    /// <summary>主题当前值的中文名。</summary>
    public string ThemeLabel => ThemeService.Label(Theme);

    /// <summary>语言当前值的中文名。</summary>
    public string LanguageLabel => Language switch
    {
        "zh-Hans" => "简体中文",
        "en-US" => "English",
        _ => "跟随系统",
    };

    /// <summary>主题下拉显示的文本列表（与 ThemeOptions 一一对应）。</summary>
    public IReadOnlyList<string> ThemeOptionLabels { get; } =
        ThemeService.Options.Select(ThemeService.Label).ToList();

    /// <summary>语言下拉显示的文本列表。</summary>
    public IReadOnlyList<string> LanguageOptionLabels { get; } =
        Loc.Options.Select(o => o switch
        {
            "zh-Hans" => "简体中文",
            "en-US" => "English",
            _ => "跟随系统",
        }).ToList();

    /// <summary>主题下拉的选中下标（ComboBox 用 SelectedIndex 绑定）。</summary>
    public int ThemeIndex
    {
        get
        {
            var i = ThemeService.Options.ToList().IndexOf(Theme);
            return i < 0 ? 0 : i;
        }
        set
        {
            if (value < 0 || value >= ThemeService.Options.Length) return;
            Theme = ThemeService.Options[value];
        }
    }

    /// <summary>语言下拉的选中下标。</summary>
    public int LanguageIndex
    {
        get
        {
            var i = Loc.Options.ToList().IndexOf(Language);
            return i < 0 ? 0 : i;
        }
        set
        {
            if (value < 0 || value >= Loc.Options.Length) return;
            Language = Loc.Options[value];
        }
    }

    /// <summary>底部版本行：Chorus 版本（来自发布 tag）+ 核心版本（核心在磁盘上才读得到）。</summary>
    public string VersionLine => string.IsNullOrWhiteSpace(CoreVersionText)
        ? $"Chorus {AppVersion}"
        : $"Chorus {AppVersion} · sing-box {CoreVersionText}";

    public SettingsViewModel()
    {
        _messageHide = new AutoHide(ClearMessage);
        LoadFrom(AppServices.Settings);
        _ = LoadCoreVersionAsync();
    }

    /// <summary>问一下 sing-box.exe 自己的版本号（`sing-box version` 的第一行）。</summary>
    private async Task LoadCoreVersionAsync()
    {
        var path = AppServices.ResolveCorePath();
        if (!File.Exists(path))
        {
            CoreVersionText = "未找到核心";
            return;
        }

        try
        {
            AppServices.Core.CorePath = path;
            var text = await AppServices.Core.GetVersionAsync();
            var match = Regex.Match(text, @"\d+\.\d+\.\d+");
            CoreVersionText = match.Success ? match.Value : "";
        }
        catch
        {
            CoreVersionText = "";
        }
    }

    private void LoadFrom(AppSettings settings)
    {
        _suppress = true;
        MixedPort = settings.MixedPort;
        ClashApiPort = settings.ClashApiPort;
        EnableTun = settings.EnableTun;
        EnableSystemProxy = settings.EnableSystemProxy;
        AllowLan = settings.AllowLan;
        CloseToTray = settings.CloseToTray;
        // 自启状态以注册表为准，不写进 settings.json：两处都存会出现状态不一致
        try { AutoStartEnabled = new AutoStartManager().IsEnabled(); }
        catch { AutoStartEnabled = false; }
        LogLevel = settings.LogLevel;
        SubscriptionUserAgent = settings.SubscriptionUserAgent;
        ApplySubscriptionRouting = settings.ApplySubscriptionRouting;
        RuleSetDownloadViaProxy = settings.RuleSetDownloadViaProxy;
        EnableIPv6 = settings.EnableIPv6;
        Theme = string.IsNullOrWhiteSpace(settings.Theme) ? "system" : settings.Theme;
        Language = string.IsNullOrWhiteSpace(settings.Language) ? "system" : settings.Language;
        ManualNodeCount = settings.Profile.Nodes.Count;
        GeoIpAutoUpdate = settings.GeoIpAutoUpdate;
        _suppress = false;

        OnPropertyChanged(nameof(GeoIpStatusText));
        OnPropertyChanged(nameof(GeoIpUpdateLabel));
        OnPropertyChanged(nameof(GeoIpUpdateEnabled));
    }

    partial void OnMixedPortChanged(int value) => OnPropertyChanged(nameof(MixedPortLabel));
    partial void OnClashApiPortChanged(int value) => OnPropertyChanged(nameof(ClashApiPortLabel));
    partial void OnManualNodeCountChanged(int value) => OnPropertyChanged(nameof(ManualNodeSummary));
    partial void OnSubscriptionUserAgentChanged(string value) => OnPropertyChanged(nameof(UserAgentLabel));
    partial void OnAppVersionChanged(string value) => OnPropertyChanged(nameof(VersionLine));
    partial void OnCoreVersionTextChanged(string value) => OnPropertyChanged(nameof(VersionLine));

    // ---- 即时生效的开关：和仪表盘的快捷开关走同一条路径，避免两处逻辑不一致 ----

    partial void OnEnableSystemProxyChanged(bool value)
    {
        if (_suppress) return;
        _ = ApplySystemProxyAsync(value);
    }

    private async Task ApplySystemProxyAsync(bool value)
    {
        await AppServices.DashboardVm.ToggleSystemProxyAsync(value);
        // 仪表盘那边切换失败会自己回弹并提示；这里跟着回弹，别让设置页显示一个假状态
        if (AppServices.Settings.EnableSystemProxy != value)
        {
            _suppress = true;
            EnableSystemProxy = !value;
            _suppress = false;
            Show("系统代理切换失败", "没能修改系统代理设置，开关已回弹。", InfoBarSeverity.Error);
        }
    }

    partial void OnEnableTunChanged(bool value)
    {
        if (_suppress) return;
        AppServices.DashboardVm.ToggleTun(value);
    }

    partial void OnAllowLanChanged(bool value)
    {
        if (_suppress) return;
        AppServices.DashboardVm.ToggleAllowLan(value);
    }

    partial void OnApplySubscriptionRoutingChanged(bool value)
    {
        if (_suppress) return;
        Apply(settings => settings.ApplySubscriptionRouting = value);
    }

    partial void OnRuleSetDownloadViaProxyChanged(bool value)
    {
        if (_suppress) return;
        Apply(settings => settings.RuleSetDownloadViaProxy = value);
    }

    partial void OnCloseToTrayChanged(bool value)
    {
        if (_suppress) return;
        Apply(settings => settings.CloseToTray = value);
    }

    /// <summary>开机自启：写 HKCU Run 项，值形如 "…\Chorus.App.exe" --start。</summary>
    partial void OnAutoStartEnabledChanged(bool value)
    {
        if (_suppress) return;
        try
        {
            new AutoStartManager().SetEnabled(value);
            Show("开机自启",
                value ? "已设置开机启动，登录后会自动启动应用并拉起核心。" : "已取消开机启动。",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            _suppress = true;
            AutoStartEnabled = !value;
            _suppress = false;
            Show("开机自启设置失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>IPv6 开关：写进配置需要重启核心，所以给个提示。</summary>
    partial void OnEnableIPv6Changed(bool value)
    {
        if (_suppress) return;
        Apply(settings => settings.EnableIPv6 = value);
        AppServices.DashboardVm.ShowHint(
            value ? "IPv6 已开启，重启核心后生效" : "IPv6 已关闭，重启核心后生效");
    }

    partial void OnThemeChanged(string value)
    {
        if (_suppress || string.IsNullOrWhiteSpace(value)) return;
        Apply(settings => settings.Theme = value);
        ThemeService.Apply(value);
        OnPropertyChanged(nameof(ThemeLabel));
    }

    partial void OnLanguageChanged(string value)
    {
        if (_suppress || string.IsNullOrWhiteSpace(value)) return;
        Apply(settings => settings.Language = value);
        Loc.SetLanguage(value);
        OnPropertyChanged(nameof(LanguageLabel));
    }

    partial void OnLogLevelChanged(string value)
    {
        // ComboBox 在 ItemsSource/SelectedItem 初始化时可能先给个空值，别当成用户操作写盘
        if (_suppress || string.IsNullOrWhiteSpace(value)) return;
        Apply(settings => settings.LogLevel = value);
    }

    partial void OnGeoIpAutoUpdateChanged(bool value)
    {
        if (_suppress) return;
        Apply(settings => settings.GeoIpAutoUpdate = value);
    }

    partial void OnGeoIpBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(GeoIpUpdateLabel));
        OnPropertyChanged(nameof(GeoIpUpdateEnabled));
    }

    // ---- GeoIP 段表：状态文本 + 立即更新 ----

    /// <summary>「已更新：198,432 条 · 2026-10-01」或「内置精简表：60 条」。</summary>
    public string GeoIpStatusText
    {
        get
        {
            if (!LocalGeoLookup.HasExternalData)
                return $"内置精简表：{LocalGeoLookup.RangeCount} 条（未下载完整数据）";

            var when = AppServices.Settings.GeoIpLastUpdated is { } stamp
                ? stamp.LocalDateTime.ToString("yyyy-MM-dd")
                : "日期未知";
            return $"已更新：{LocalGeoLookup.RangeCount:N0} 条 · {when}";
        }
    }

    public string GeoIpUpdateLabel => GeoIpBusy ? "更新中…" : "立即更新";

    public bool GeoIpUpdateEnabled => !GeoIpBusy;

    /// <summary>点「立即更新」：下载全球段表、落盘、装载进查询表。</summary>
    [RelayCommand]
    private async Task UpdateGeoIpAsync()
    {
        if (GeoIpBusy) return;

        GeoIpBusy = true;
        Show("正在更新 GeoIP 数据", "正在下载全球 IP 段表，可能需要几十秒…", InfoBarSeverity.Informational);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            var result = await GeoIpDataUpdater.DownloadAndSaveAsync(http);

            var settings = AppServices.Settings;
            settings.GeoIpLastUpdated = result.UpdatedAt;
            settings.GeoIpEntryCount = result.Count;
            settings.GeoIpSource = result.Source;
            AppServices.Store.Save(settings);

            OnPropertyChanged(nameof(GeoIpStatusText));
            Show("GeoIP 数据已更新",
                $"共 {result.Count:N0} 条段，来源 {ShortHost(result.Source)}。",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            Show("更新失败", "所有数据源都不可用：" + ex.GetBaseException().Message,
                InfoBarSeverity.Error);
        }
        finally
        {
            GeoIpBusy = false;
            OnPropertyChanged(nameof(GeoIpStatusText));
        }
    }

    /// <summary>启动时调用：开关开着、且距上次更新超过 30 天，就在后台拉一次。</summary>
    public async Task EnsureGeoIpAutoUpdateAsync()
    {
        var settings = AppServices.Settings;
        if (!settings.GeoIpAutoUpdate) return;

        if (settings.GeoIpLastUpdated is { } last
            && DateTimeOffset.Now - last < TimeSpan.FromDays(30))
        {
            return;
        }

        await UpdateGeoIpAsync();
    }

    private static string ShortHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

    /// <summary>端口由对话框输入后调用；返回 false 表示数值超出 1-65535。</summary>
    public bool TrySetPort(int port, bool mixed)
    {
        if (port is < 1 or > 65535) return false;
        var settings = AppServices.Settings;
        if (mixed) settings.MixedPort = port;
        else settings.ClashApiPort = port;
        AppServices.Store.Save(settings);
        _suppress = true;
        if (mixed) MixedPort = port;
        else ClashApiPort = port;
        _suppress = false;
        return true;
    }

    /// <summary>User-Agent 由对话框输入后调用；留空则回落到默认值。</summary>
    public void SetUserAgent(string? userAgent)
    {
        var agent = (userAgent ?? "").Trim();
        if (agent.Length == 0) agent = SubscriptionService.DefaultUserAgent;
        var settings = AppServices.Settings;
        settings.SubscriptionUserAgent = agent;
        AppServices.Subscriptions.UserAgent = agent;
        AppServices.Store.Save(settings);
        _suppress = true;
        SubscriptionUserAgent = agent;
        _suppress = false;
    }

    public async Task ImportAsync()
    {
        var nodes = new List<NodeEntry>();
        var errors = new List<string>();
        try
        {
            if (ShareLinks.Trim().Length > 0)
            {
                var (parsed, parseErrors) = SubscriptionParser.Parse(ShareLinks);
                nodes.AddRange(parsed);
                errors.AddRange(parseErrors);
            }
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
        }

        if (nodes.Count > 0)
        {
            // 手动节点追加到现有列表（不再覆盖订阅带来的节点）
            var settings = AppServices.Settings;
            settings.Profile.Nodes.AddRange(nodes);
            AppServices.Store.Save(settings);
            ManualNodeCount = settings.Profile.Nodes.Count;
            ShareLinks = "";
        }

        if (nodes.Count == 0 && errors.Count == 0)
        {
            Show("没有可导入的内容", "先粘贴至少一条分享链接（每行一条）。", InfoBarSeverity.Informational);
            return;
        }

        var summary = $"导入 {nodes.Count} 个节点，失败 {errors.Count} 条。当前手动节点共 {ManualNodeCount} 个。";
        Show(
            nodes.Count > 0 ? "导入完成" : "导入失败",
            errors.Count > 0 ? summary + " 首个错误：" + errors[0] : summary,
            nodes.Count > 0 ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    /// <summary>清空手动添加的节点（不影响订阅节点）。</summary>
    public void ClearManualNodes()
    {
        var settings = AppServices.Settings;
        if (settings.Profile.Nodes.Count == 0)
        {
            Show("提示", "当前没有手动节点。", InfoBarSeverity.Informational);
            return;
        }
        settings.Profile.Nodes.Clear();
        AppServices.Store.Save(settings);
        ManualNodeCount = 0;
        Show("已清空", "手动节点已清空（订阅节点不受影响）。若核心正在运行，重启核心后生效。",
            InfoBarSeverity.Informational);
    }

    /// <summary>写入设置并保存（所有即时生效项的统一出口）。</summary>
    private static void Apply(Action<AppSettings> mutate)
    {
        var settings = AppServices.Settings;
        mutate(settings);
        AppServices.Store.Save(settings);
    }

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

    private void ClearMessage()
    {
        _messageHide.Cancel();
        if (!HasMessage) return;
        HasMessage = false;
        MessageTitle = "";
        MessageText = "";
    }
}
