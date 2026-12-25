using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Chorus.App.Services;
using Chorus.App.ViewModels;
using Chorus.Core;

namespace Chorus.App.Views;

/// <summary>
/// 设置页（排布与交互参考 Bettbox）：整行可点，开关类点一下即翻转并立刻写盘；
/// 端口 / UA / 手动节点这类需要输入的行，点击弹对话框，校验通过才写盘。
/// </summary>
public sealed partial class SettingsPage : Page
{
    public SettingsViewModel Vm { get; } = AppServices.SettingsVm;

    public SettingsPage()
    {
        InitializeComponent();
    }

    /// <summary>行点击 = 翻转该行右侧的开关（开关本身 IsHitTestVisible=False，避免点两次）。</summary>
    private void ToggleRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement row || row.Tag is not string key) return;
        var toggle = key switch
        {
            "allowLan" => AllowLanToggle,
            "systemProxy" => SystemProxyToggle,
            "tun" => TunToggle,
            "ipv6" => Ipv6Toggle,
            "routing" => RoutingToggle,
            "ruleSetProxy" => RuleSetProxyToggle,
            "closeToTray" => CloseToTrayToggle,
            "autoStart" => AutoStartToggle,
            "geoIp" => GeoIpToggle,
            _ => (ToggleSwitch?)null,
        };
        if (toggle is not null) toggle.IsOn = !toggle.IsOn;
    }

    private async void MixedPortRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var port = await PromptPortAsync("混合代理端口", "HTTP 与 SOCKS 共用同一个端口。核心正在运行时，重启核心后生效。", Vm.MixedPort);
        if (port is int value) Vm.TrySetPort(value, mixed: true);
    }

    private async void ClashApiPortRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var port = await PromptPortAsync("Clash API 端口", "策略组、规则与延迟测速都走这个接口。核心正在运行时，重启核心后生效。", Vm.ClashApiPort);
        if (port is int value) Vm.TrySetPort(value, mixed: false);
    }

    private async void UserAgentRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var box = new TextBox
        {
            Text = Vm.SubscriptionUserAgent,
            PlaceholderText = SubscriptionService.DefaultUserAgent,
        };
        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(Hint("转换服务按 UA 决定返回格式。常见取值：sing-box、clash-verge/v2.0.0、clash.meta、v2rayN/6.31；留空则用 sing-box。"));
        panel.Children.Add(box);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "拉取订阅时的 User-Agent",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Vm.SetUserAgent(box.Text);
    }

    private async void ManualRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var box = new TextBox
        {
            AcceptsReturn = true,
            Height = 150,
            TextWrapping = TextWrapping.Wrap,
            PlaceholderText = "ss://… / vmess://… / vless://… 每行一条",
            Text = Vm.ShareLinks,
        };
        box.TextChanged += (_, _) => Vm.ShareLinks = box.Text;

        var count = new TextBlock { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        void RefreshCount() => count.Text = Vm.ManualNodeCount == 0
            ? "当前没有手动节点"
            : $"当前手动节点：{Vm.ManualNodeCount} 个";
        RefreshCount();

        var clear = new Button { Content = "清空手动节点", FontSize = 12 };
        clear.Click += (_, _) =>
        {
            Vm.ClearManualNodes();
            RefreshCount();
        };

        var bottom = new Grid { ColumnSpacing = 8 };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.Children.Add(count);
        Grid.SetColumn(clear, 1);
        bottom.Children.Add(clear);

        var panel = new StackPanel { Spacing = 10, MinWidth = 420 };
        panel.Children.Add(Hint("支持 ss / vmess / vless / trojan / hysteria2 / anytls。导入的节点追加到现有手动节点，与订阅节点合并生效。"));
        panel.Children.Add(box);
        panel.Children.Add(bottom);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "手动节点",
            Content = panel,
            PrimaryButtonText = "导入",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await Vm.ImportAsync();
    }

    /// <summary>端口输入框：校验不过就不关对话框，把错误写在输入框下面。</summary>
    private async Task<int?> PromptPortAsync(string title, string hint, int current)
    {
        var box = new TextBox { Text = current.ToString(), Header = "端口号（1-65535）" };
        var error = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.Crimson),
        };

        var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
        panel.Children.Add(Hint(hint));
        panel.Children.Add(box);
        panel.Children.Add(error);

        int? result = null;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!int.TryParse(box.Text.Trim(), out var port) || port is < 1 or > 65535)
            {
                args.Cancel = true;
                error.Text = "端口号必须是 1-65535 之间的整数。";
                error.Visibility = Visibility.Visible;
                return;
            }
            result = port;
        };
        await dialog.ShowAsync();
        return result;
    }

    private void Message_Closed(InfoBar sender, InfoBarClosedEventArgs args) => Vm.DismissMessage();

    // ---- 高级：自定义策略组 / 规则 / DNS / 覆写 / 备份 ----
    // 列表类编辑用「每行一条、| 分隔」的文本形式：简单、能粘贴、校验在保存时做。

    private async Task<string?> PromptLinesAsync(string title, string hint, string initial)
    {
        var box = new TextBox
        {
            AcceptsReturn = true,
            Height = 220,
            TextWrapping = TextWrapping.NoWrap,
            Text = initial,
            FontFamily = new FontFamily("Consolas"),
        };
        var panel = new StackPanel { Spacing = 10, MinWidth = 520 };
        panel.Children.Add(Hint(hint));
        panel.Children.Add(box);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
    }

    private static IEnumerable<string[]> ParseLines(string text) =>
        text.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('|').Select(p => p.Trim()).ToArray());

    private void SaveSettings() => AppServices.Store.Save(AppServices.Settings);

    private async void CustomGroupsRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var settings = AppServices.Settings;
        var initial = string.Join("\n", settings.Profile.Groups.Select(g =>
            $"{g.Name} | {g.Type} | {string.Join(", ", g.Members)}"));
        var text = await PromptLinesAsync(
            "自定义策略组",
            "每行一组：名称 | 类型(selector/urltest/loadbalance) | 成员（逗号分隔，支持节点名、组名、*、*香港* 通配）。重启核心后生效。",
            initial);
        if (text is null) return;
        settings.Profile.Groups = ParseLines(text)
            .Where(p => p.Length >= 2 && p[0].Length > 0)
            .Select(p => new Chorus.Core.Models.ProxyGroup
            {
                Name = p[0],
                Type = p[1].ToLowerInvariant() is "urltest" or "loadbalance" ? p[1].ToLowerInvariant() : "selector",
                Members = p.Length > 2
                    ? p[2].Split(',').Select(m => m.Trim()).Where(m => m.Length > 0).ToList()
                    : [],
            })
            .ToList();
        SaveSettings();
    }

    private async void CustomRulesRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var settings = AppServices.Settings;
        var initial = string.Join("\n", settings.CustomRules.Select(r =>
            $"{r.Kind} | {r.Value} | {r.Outbound}"));
        var text = await PromptLinesAsync(
            "自定义规则",
            "每行一条：类型 | 值 | 出站。类型：process（进程名）/ domain / domain_suffix / domain_keyword / ip_cidr；出站填策略组名、节点名、DIRECT 或 REJECT。优先级高于订阅规则，重启核心后生效。",
            initial);
        if (text is null) return;
        settings.CustomRules = ParseLines(text)
            .Where(p => p.Length >= 3)
            .Select(p => new Chorus.Core.Models.CustomRule
            {
                Kind = p[0].ToLowerInvariant(),
                Value = p[1],
                Outbound = p[2],
            })
            .ToList();
        SaveSettings();
    }

    private async void CustomDnsRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var settings = AppServices.Settings;
        var lines = settings.CustomDnsServers.Select(s =>
            $"{s.Tag} | {s.Type} | {s.Server} | {s.Detour ?? ""}");
        var initial = string.Join("\n", lines)
            + (string.IsNullOrWhiteSpace(settings.CustomDnsFinal)
                ? ""
                : $"\nfinal | {settings.CustomDnsFinal}");
        var text = await PromptLinesAsync(
            "自定义 DNS",
            "每行一个服务器：标签 | 类型(https/tls/udp/tcp/local) | 服务器地址 | 出站（留空直连）。同标签覆盖内置服务器；另起一行写 final | 标签 指定默认服务器。重启核心后生效。",
            initial);
        if (text is null) return;
        var servers = new List<Chorus.Core.Models.CustomDnsServer>();
        string? final = null;
        foreach (var p in ParseLines(text))
        {
            if (p[0].Equals("final", StringComparison.OrdinalIgnoreCase) && p.Length >= 2)
                final = p[1];
            else if (p.Length >= 3)
                servers.Add(new Chorus.Core.Models.CustomDnsServer
                {
                    Tag = p[0],
                    Type = p[1].ToLowerInvariant(),
                    Server = p[2],
                    Detour = p.Length > 3 && p[3].Length > 0 ? p[3] : null,
                });
        }
        settings.CustomDnsServers = servers;
        settings.CustomDnsFinal = final;
        SaveSettings();
    }

    private async void OverrideRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        var settings = AppServices.Settings;
        var text = await PromptLinesAsync(
            "覆写配置",
            "JSON 对象，生成配置的最后一步深合并（对象递归合并，数组/标量整体替换）。例如 {\"log\":{\"level\":\"debug\"}}。留空表示不用覆写。重启核心后生效。",
            settings.OverrideJson ?? "");
        if (text is null) return;
        settings.OverrideJson = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        SaveSettings();
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedFileName = "chorus-backup",
            DefaultFileExtension = ".json",
        };
        picker.FileTypeChoices.Add("JSON", [".json"]);
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(AppServices.MainWindow!));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        AppServices.Store.ExportTo(file.Path, AppServices.Settings);
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(AppServices.MainWindow!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "导入配置",
            Content = "导入会覆盖当前全部配置（订阅、节点、自定义项），导入后需要重启应用。继续吗？",
            PrimaryButtonText = "导入并退出",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        AppServices.Store.ImportFrom(file.Path);
        Application.Current.Exit();
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Opacity = 0.7,
        TextWrapping = TextWrapping.Wrap,
    };
}
