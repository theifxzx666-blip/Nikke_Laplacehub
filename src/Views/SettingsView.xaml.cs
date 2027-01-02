using System.Windows;
using System.Windows.Media;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Controls;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Views;

public partial class SettingsView : UserControl
{
    private bool _loading;

    /// <summary>存档路径那一行是代码生成的，文本引用自己留着，别再挂到 XAML 上。</summary>
    private System.Windows.Controls.TextBlock DbPathText = null!;

    /// <summary>
    /// 背景滑块的落盘/重算防抖：拖动过程只改廉价属性，停手 350ms 才重算模糊并写配置。
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _bgDebounce = new()
    {
        Interval = TimeSpan.FromMilliseconds(350)
    };

    public SettingsView()
    {
        InitializeComponent();
        _bgDebounce.Tick += (_, _) =>
        {
            _bgDebounce.Stop();
            ApplyAndSave();
        };
        Loaded += (_, _) => LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = AppServices.Settings;

        switch (s.BackgroundMode)
        {
            case "image": RbImage.IsChecked = true; break;
            case "solid": RbSolid.IsChecked = true; break;
            default: RbSystem.IsChecked = true; break;
        }

        switch (s.Theme)
        {
            case ThemeService.Light: RbThemeLight.IsChecked = true; break;
            default: RbThemeDark.IsChecked = true; break;
        }

        TxtImage.Text = string.IsNullOrWhiteSpace(s.BackgroundImage) ? "" : Path.GetFileName(s.BackgroundImage);
        SldBlur.Value = Math.Clamp(s.BackgroundBlur, 0, 40);
        SldDim.Value = Math.Clamp(s.BackgroundDim, 0, 80);
        TxtColor.Text = s.BackgroundColor;

        try
        {
            var cfg = ConfigStore.Load();
            GmUserBox.Text = cfg?.GmUser ?? "";
            GmPassBox.Password = "";
            if (cfg is { GmRemember: true } && !string.IsNullOrWhiteSpace(cfg.GmPassword))
            {
                var raw = ProtectedData.Unprotect(Convert.FromBase64String(cfg.GmPassword), null, DataProtectionScope.CurrentUser);
                GmPassBox.Password = Encoding.UTF8.GetString(raw);
            }
            ChkGmRemember.IsChecked = cfg?.GmRemember ?? true;
            ChkGmClear.IsChecked = cfg?.GmClearOnExit ?? false;
            ChkOfflineMode.IsChecked = cfg?.OfflineMode == true;
        }
        catch (Exception ex) { LogService.Current?.Warn("读取设置失败：" + ex.Message); }

        UpdatePanels();
        RefreshCacheText();
        BuildPathSection();
        DbPathText.Text = AppServices.Archive.DbPath ?? "未定位到 db.json";
        // Win11 与 Win10 的差异（Mica 可用性、窗口圆角）经常被问到，直接把系统版本摆出来
        var osVer = Environment.OSVersion.Version;
        string osName = osVer.Build >= 22000 ? "Windows 11" : "Windows 10";
        AboutVersionText.Text = $"版本 v{SelfUpdateChecker.CurrentVersion} · {osName} {osVer.Build}";
        _loading = false;
    }

    private void UpdatePanels()
    {
        RefreshBackgroundPreview();
        ImagePanel.Visibility = RbImage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ColorPanel.Visibility = RbSolid.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 离线模式：全局配置，存进 AppConfig 并立刻作用到 LauncherState。
    /// 开关后清一次清单缓存与缓存探测——留着切换前那份，回到版更页会显示旧结论。
    /// </summary>
    private void ChkOfflineMode_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var cfg = ConfigStore.Load() ?? new AppConfig();
        cfg.OfflineMode = ChkOfflineMode.IsChecked == true;
        ConfigStore.Save(cfg);
        LauncherState.SetOffline(cfg.OfflineMode);
        ClientManager.ClearManifestCache();
        ServerCache.InvalidateProbe();
        AppServices.Log.Info(cfg.OfflineMode ? "离线模式已开启：跳过所有联网检查" : "离线模式已关闭");
        AppServices.Toast.Show(cfg.OfflineMode ? "已开启离线模式" : "已关闭离线模式",
            cfg.OfflineMode ? "版更页只显示本地状态，不再联网检查" : "回到版更页会自动重新检查");
        if (Window.GetWindow(this) is ShellWindow shell) shell.SyncOfflineToggle(cfg.OfflineMode);
    }

    private void RefreshCacheText()
    {
        int inMemory = 0, onDisk = 0;
        var parts = new List<string>();
        DateTime? newest = null;

        foreach (var (type, title) in GameDataTypes.All)
        {
            int n = AppServices.Catalog.CachedCount(type);
            if (n > 0) { inMemory++; parts.Add($"{title} {n}"); }

            var at = AppServices.Catalog.CachedAt(type);
            if (at is not null)
            {
                onDisk++;
                if (newest is null || at > newest) newest = at;
            }
        }

        int total = GameDataTypes.All.Length;

        // 内存里没有不代表没预载：磁盘缓存同样可以直接用，不该报「尚未预载入」
        if (inMemory == 0 && onDisk > 0)
        {
            string when = newest is null ? "" : $"，{AgoText(newest.Value)}更新";
            CacheText.Text = $"磁盘缓存已就绪 {onDisk}/{total} 类{when}；未打开过的页面在首次进入时直接读缓存，不再请求服务端";
            return;
        }

        CacheText.Text = inMemory == 0
            ? "尚未预载入任何数据"
            : $"已载入 {inMemory}/{total} 类：" + string.Join(" · ", parts.Take(6))
              + (parts.Count > 6 ? " …" : "");
    }

    private static string AgoText(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "刚刚";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} 分钟前";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} 小时前";
        return $"{(int)d.TotalDays} 天前";
    }

    // ───────────────────────────── 主题 ─────────────────────────────

    private void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        string mode = RbThemeLight.IsChecked == true ? ThemeService.Light
            : ThemeService.Dark;

        if (Window.GetWindow(this) is ShellWindow shell) shell.ApplyThemePreference(mode);
    }

    internal void SyncThemeSelection(string mode)
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            RbThemeLight.IsChecked = mode == ThemeService.Light;
            RbThemeDark.IsChecked = mode == ThemeService.Dark;
        }
        finally { _loading = wasLoading; }
        RefreshBackgroundPreview();
    }

    // ───────────────────────────── 背景 ─────────────────────────────

    private void BgMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var s = AppServices.Settings;
        s.BackgroundMode = RbImage.IsChecked == true ? "image"
            : RbSolid.IsChecked == true ? "solid"
            : "system";

        UpdatePanels();
        ApplyAndSave();
    }

    private void Sld_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;

        AppServices.Settings.BackgroundBlur = SldBlur.Value;
        AppServices.Settings.BackgroundDim = SldDim.Value;

        // 拖动过程只改预览属性（BlurEffect.Radius / 遮罩透明度），不重算缓存。
        // 以前每次 ValueChanged 都走 ApplyBackground → LoadBlurred（640px 高斯 + 落盘 PNG），
        // 主线程被占满，鼠标事件堆积，看起来就是「滑块不跟手、每次只跳 1 级」。
        if (Window.GetWindow(this) is ShellWindow shell)
            shell.PreviewBackground(SldBlur.Value, SldDim.Value);
        RefreshBackgroundPreview();

        _bgDebounce.Stop();
        _bgDebounce.Start();
    }

    private void TxtColor_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;

        string v = TxtColor.Text?.Trim() ?? "";
        if (v.Length == 0) return;

        AppServices.Settings.BackgroundColor = v;
        ApplyAndSave();
    }

    private void BtnPickImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择背景图片",
            Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif"
        };

        if (dlg.ShowDialog() != true) return;

        try
        {
            string copied = AppServices.Background.Import(dlg.FileName);

            string old = AppServices.Settings.BackgroundImage;
            AppServices.Settings.BackgroundImage = copied;
            AppServices.Settings.BackgroundMode = "image";

            _loading = true;
            RbImage.IsChecked = true;
            TxtImage.Text = Path.GetFileName(copied);
            UpdatePanels();
            _loading = false;

            ApplyAndSave();
            AppServices.Background.DeleteIfUnused(old, copied);
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("导入背景图失败：" + ex.Message);
        }
    }

    private void BtnRedetect_Click(object sender, RoutedEventArgs e) => RedetectPaths();

    private void BtnAbout_Click(object sender, RoutedEventArgs e) => AboutDialogs.ShowAbout(Window.GetWindow(this));

    private void BtnReset_Click(object sender, RoutedEventArgs e)
    {
        var s = AppServices.Settings;
        s.BackgroundMode = "system";
        s.BackgroundBlur = 18;
        s.BackgroundDim = 45;
        s.BackgroundColor = Laplacehub.Services.ThemeService.DefaultSolidBackground;

        LoadFromSettings();
        ApplyAndSave();
    }

    private void BtnSaveGmAccount_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cfg = ConfigStore.Load() ?? new AppConfig();
            bool remember = ChkGmRemember.IsChecked == true;
            cfg.GmUser = GmUserBox.Text.Trim();
            cfg.GmRemember = remember;
            cfg.GmClearOnExit = ChkGmClear.IsChecked == true;
            cfg.GmPassword = remember && GmPassBox.Password.Length > 0
                ? Convert.ToBase64String(ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(GmPassBox.Password), null, DataProtectionScope.CurrentUser))
                : "";
            ConfigStore.Save(cfg);
            AppServices.Log.Success("GM 账号已保存");
            AppServices.Toast.Show("已保存", "GM 账号设置已更新");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("保存 GM 账号失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 路径区只留真正需要人管的几项：工作目录、私服客户端、服务端、官服客户端、存档、日志。
    /// 启动器/补丁/备份/背景图这些是从上面几项派生的，列出来只能让人以为自己要一项项填。
    /// 卡片外壳和「重新扫描」在 XAML 里，这里只负责把行拼进去。
    /// </summary>
    void BuildPathSection()
    {
        PathSection.Children.Clear();
        var cfg = ConfigStore.Load() ?? new AppConfig();

        AddPathRow(PathSection, "工作目录", cfg.Root, "选取", () => BrowseRoot(false), WarnPrivate(cfg));
        AddPathRow(PathSection, "私服客户端", cfg.ClientRoot, "选取", () => BrowseDir(true), WarnClient(cfg));
        AddPathRow(PathSection, "服务端目录", cfg.ServerDir, "选取", () => BrowseDir(false), WarnServer(cfg));
        AddPathRow(PathSection, "官服客户端", cfg.OfficialRoot, "选取", () => BrowseRoot(true), WarnOfficial(cfg));
        AddArchiveRow(PathSection);
        AddPathRow(PathSection, "日志目录", ConfigStore.LogDir, null, null, null);
    }

    /// <summary>一行 = 名称 / 路径（等宽、超长省略、悬停看全文）/ 操作按钮。⚠ 只标在路径尾部，原因进 ToolTip。</summary>
    void AddPathRow(StackPanel panel, string name, string? path, string? browseText, Action? browseAction, string? warn)
    {
        var row = PathRow(name, out var pathText, out var actions);

        pathText.Text = (string.IsNullOrWhiteSpace(path) ? "未设置" : path) + (warn is null ? "" : "  ⚠");
        pathText.ToolTip = (warn is null ? "" : warn + "\r\n")
                           + (string.IsNullOrWhiteSpace(path) ? "未设置" : path)
                           + "\r\n点击复制路径";
        if (warn is not null)
            pathText.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "StatusWarnBrush");

        // 路径行单击即复制：要贴给别人看时不用先选中再 Ctrl+C（长路径还容易选歪）
        if (!string.IsNullOrWhiteSpace(path))
        {
            pathText.Cursor = System.Windows.Input.Cursors.Hand;
            pathText.MouseLeftButtonUp += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(path);
                    AppServices.Toast.Show("已复制", name + " 路径已复制到剪贴板");
                }
                catch (Exception ex)
                {
                    AppServices.Log.Warn("复制路径失败：" + ex.Message);
                }
            };
        }

        if (browseText is not null && browseAction is not null)
        {
            var browse = RowButton(browseText);
            browse.Click += (_, _) => browseAction();
            actions.Children.Add(browse);
        }

        var open = RowButton("打开");
        open.IsEnabled = !string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path));
        open.Click += (_, _) => OpenPath(path, false);
        actions.Children.Add(open);

        panel.Children.Add(row);
    }

    /// <summary>存档和路径项放同一张卡里：它们本来就是同一类「去哪读写」的配置。</summary>
    void AddArchiveRow(StackPanel panel)
    {
        var row = PathRow("存档 db.json", out var pathText, out var actions);
        DbPathText = pathText;
        DbPathText.Text = AppServices.Archive.DbPath ?? "未定位到 db.json";
        DbPathText.ToolTip = DbPathText.Text;

        var change = RowButton("更改");
        change.Click += (_, _) => BtnChangeDb_Click(this, new RoutedEventArgs());
        actions.Children.Add(change);

        var open = RowButton("打开");
        open.Click += (_, _) => OpenPath(AppServices.Archive.DbPath, true);
        actions.Children.Add(open);

        panel.Children.Add(row);
    }

    /// <summary>路径行骨架：名称 96 / 路径 * / 按钮 Auto。</summary>
    Grid PathRow(string name, out System.Windows.Controls.TextBlock pathText, out StackPanel actions)
    {
        var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = name,
            FontSize = UiMetrics.F11_5,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });

        pathText = new System.Windows.Controls.TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = UiMetrics.F11_5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(pathText, 1);
        row.Children.Add(pathText);

        actions = new StackPanel { Orientation = Orientation.Horizontal };
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);
        return row;
    }

    static Wpf.Ui.Controls.Button RowButton(string text) => new()
    {
        Content = text,
        Height = 26,
        Padding = new Thickness(10, 0, 10, 0),
        Margin = new Thickness(6, 0, 0, 0)
    };

    void BrowseRoot(bool official)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = official ? "选择官服客户端目录" : "选择工作目录" };
        if (dlg.ShowDialog() != true) return;
        var cfg = ConfigStore.Load() ?? new AppConfig();
        if (official)
        {
            cfg.OfficialRoot = dlg.FolderName;
        }
        else
        {
            cfg.Root = dlg.FolderName;
            cfg.ClientRel = RootResolver.DefaultClientRel;
            cfg.ServerRel = RootResolver.DefaultServerRel;
            cfg.OfficialRoot = null;
            PathService.ResolveWorkspace(cfg);
            ConfigStore.SetRoot(cfg.Root);
            RootResolver.EnsureDirs(cfg.Root);
            RootResolver.Remember(cfg.Root);
            AppServices.Dialog.Info(Window.GetWindow(this), "工作目录", "已按新工作空间识别路径。其他盘的安装可分别选取。");
        }
        ConfigStore.Save(cfg);
        BuildPathSection();
        LauncherState.SetServerReady(LauncherState.ServerReady);
        _ = RefreshEnvAsync();
    }

    /// <summary>单独选客户端或服务端目录（旧机器上两者经常不在同一个父目录里）。</summary>
    void BrowseDir(bool client)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = client ? "选择私服客户端目录（含 sail_files 的那一层）" : "选择 EpinelPS 服务端目录（含 EpinelPS.exe）"
        };
        if (dlg.ShowDialog() != true) return;

        var cfg = ConfigStore.Load() ?? new AppConfig();
        if (string.IsNullOrWhiteSpace(cfg.Root))
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "路径", "还没设置工作目录，先在「设置 → 文件路径」里选一个。");
            return;
        }

        if (client)
        {
            var selected = dlg.FolderName;
            if (!PathProbe.IsClientDir(selected))
            {
                var parent = Directory.GetParent(selected)?.FullName;
                var hits = PathProbe.Scan(0, 400, preferredRoots: [selected], includeDrives: false)
                    .Where(h => h.Kind != PathKind.Server).ToList();
                if (parent is not null && PathProbe.IsClientDir(parent)) selected = parent;
                else if (hits.Count == 1) selected = hits[0].Dir;
                else if (hits.Count > 1)
                {
                    AppServices.Dialog.Info(Window.GetWindow(this), "路径", "发现多个安装，请选到包含 sail_files 的目录。");
                    return;
                }
            }
            var server = string.IsNullOrWhiteSpace(cfg.ServerRel) ? null : cfg.ServerDir;
            var serverMissing = cfg.ServerExePath is null || !File.Exists(cfg.ServerExePath);
            if (serverMissing) server = PathProbe.FindServerNear(selected) ?? server;
            var (cl, sv) = RootResolver.RelFromDirs(cfg.Root, selected, server);
            cfg.ClientRel = cl;
            cfg.ServerRel = sv;
        }
        else
        {
            var (cl, sv) = RootResolver.RelFromDirs(cfg.Root, cfg.ClientRel, dlg.FolderName);
            cfg.ClientRel = cl;
            cfg.ServerRel = sv;
            if (!PathService.ClientConfigured(cfg))
            {
                var near = PathProbe.FindClientNear(dlg.FolderName);
                if (near is not null) cfg.ClientRel = RootResolver.RelFromDirs(cfg.Root, near, cfg.ServerRel).ClientRel;
            }
        }

        ConfigStore.Save(cfg);
        BuildPathSection();
        LauncherState.SetServerReady(LauncherState.ServerReady);
        _ = RefreshEnvAsync();
    }

    void BrowseBackground()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择背景图", Filter = "图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp" };
        if (dlg.ShowDialog() != true) return;
        AppServices.Settings.BackgroundImage = dlg.FileName; AppServices.SaveSettings(); BuildPathSection();
    }

    async void RedetectPaths()
    {
        if (!JobManager.TryStart(JobKind.Check, "重新扫描路径", out var job))
        {
            AppServices.Toast.Show("已有扫描在运行", "等它结束再试");
            return;
        }

        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try
        {
        var hits = await Task.Run(() =>
        {
            // 先扫用户配置过的目录（允许更深），再兜底全盘浅扫。
            // 以前一律全盘 2 层：装得深的用户「重新扫描」永远扫不到，还得手动选。
            var cfg0 = ConfigStore.Load() ?? new AppConfig();
            var preferred = new[] { cfg0.Root, cfg0.ClientRoot, cfg0.ServerDir, cfg0.OfficialRoot }
                .Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p)!)
                .Select(p => p!)
                .ToList();
            if (cfg0.ClientRoot is { } clientRoot && PathService.ClientConfigured(cfg0) &&
                cfg0.ServerDir is { } serverDir && PathService.ServerConfigured(cfg0))
                return new List<PathHit>
                {
                    new(PathKind.Client, clientRoot, null, null),
                    new(PathKind.Server, serverDir, null, null)
                };
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(job.Token);
            budget.CancelAfter(TimeSpan.FromSeconds(5));
            return PathProbe.Scan(2, 1500, budget.Token, preferred);
        }, job.Token);

        var current = ConfigStore.Load() ?? new AppConfig();
        PathHit? Pick(PathKind kind, string? preferred)
        {
            var candidates = hits.Where(h => h.Kind == kind).ToList();
            var exact = candidates.Find(h => string.Equals(h.Dir, preferred, StringComparison.OrdinalIgnoreCase));
            if (exact is not null) return exact;
            if (current.Root is { } root)
            {
                var local = candidates.Where(h => h.Dir.StartsWith(Path.TrimEndingDirectorySeparator(root) +
                    Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList();
                if (local.Count > 0) candidates = local;
            }
            return candidates.Count == 1 ? candidates[0] : null;
        }
        var client = Pick(PathKind.Client, current.ClientRoot);
        var server = Pick(PathKind.Server, current.ServerDir);
        var official = Pick(PathKind.Official, current.OfficialRoot);

        var cfg = current;
        var changed = new List<string>();

        // 工作目录还没定：用扫到的位置推一个（客户端和服务端同父目录时就是那个父目录）
        if (string.IsNullOrWhiteSpace(cfg.Root) || !Directory.Exists(cfg.Root))
        {
            var root = RootResolver.SuggestRoot(client?.Dir, server?.Dir);
            try
            {
                Directory.CreateDirectory(root);
                if (RootResolver.Validate(root).Ok)
                {
                    cfg.Root = root;
                    ConfigStore.SetRoot(root);
                    RootResolver.EnsureDirs(root);
                    RootResolver.Remember(root);
                    changed.Add("工作目录=" + root);
                }
            }
            catch (Exception ex) { LogService.Current?.Warn("记忆工作目录失败：" + ex.Message); }
        }

        if (!string.IsNullOrWhiteSpace(cfg.Root))
        {
            var (cl, sv) = RootResolver.RelFromDirs(cfg.Root,
                client?.Dir ?? cfg.ClientRel, server?.Dir ?? cfg.ServerRel);
            if (cl != cfg.ClientRel) { cfg.ClientRel = cl; changed.Add("客户端=" + (client?.Dir ?? cl)); }
            if (sv != cfg.ServerRel) { cfg.ServerRel = sv; changed.Add("服务端=" + (server?.Dir ?? sv)); }
        }
        if (official is not null && official.Dir != cfg.OfficialRoot)
        {
            cfg.OfficialRoot = official.Dir;
            changed.Add("官服=" + official.Dir);
        }

        if (changed.Count > 0) ConfigStore.Save(cfg);
        BuildPathSection();
        LauncherState.SetServerReady(LauncherState.ServerReady);
        _ = RefreshEnvAsync();

        var clientResult = PathService.ClientConfigured(cfg) ? cfg.ClientRoot : "未确认，请选取含 sail_files 的目录";
        var serverResult = PathService.ServerConfigured(cfg) ? cfg.ServerDir : "未确认，请选取含 EpinelPS.exe 的目录";
        var summary = $"私服客户端：{clientResult}\n私服服务端：{serverResult}";
        if (changed.Count > 0) summary += "\n已更新配置：" + string.Join("、", changed);
        AppServices.Log.Info("路径核对：" + summary.Replace("\n", "；"));
        AppServices.Dialog.Info(Window.GetWindow(this), "路径核对", summary);
        }
        catch (OperationCanceledException) { /* ignore: 用户取消扫描 */ }
        catch (Exception ex) { LogService.Current?.Warn("重新扫描失败：" + ex.Message); }
        finally
        {
            System.Windows.Input.Mouse.OverrideCursor = null;
            job.Dispose();
        }
    }

    static void OpenPath(string? path, bool parent)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var target = parent && File.Exists(path) ? Path.GetDirectoryName(path)! : path;
        if (Directory.Exists(target) || File.Exists(target)) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    static string? WarnOfficial(AppConfig cfg)
    {
        if (cfg.OfficialRoot is null || !Directory.Exists(cfg.OfficialRoot)) return "官服客户端目录不存在";
        var nested = Path.Combine(cfg.OfficialRoot, @"NIKKE\sail_files\sail_version.dat");
        var flat = Path.Combine(cfg.OfficialRoot, @"sail_files\sail_version.dat");
        return File.Exists(nested) || File.Exists(flat) ? null : "这个目录下没找到 sail_files\\sail_version.dat";
    }

    static string? WarnPrivate(AppConfig cfg) =>
        cfg.Root is null || !Directory.Exists(cfg.Root) ? "工作目录不存在" : null;

    static string? WarnServer(AppConfig cfg) =>
        cfg.ServerExePath is null || !File.Exists(cfg.ServerExePath) ? "缺少 EpinelPS.exe" : null;

    static string? WarnClient(AppConfig cfg) =>
        cfg.ClientRoot is null || !File.Exists(Path.Combine(cfg.ClientRoot, @"sail_files\sail_version.dat"))
            ? "客户端未安装（缺 sail_files\\sail_version.dat）" : null;

    async Task RefreshEnvAsync()
    {
        try { LauncherState.SetEnvReport(await EnvCheckService.RunAsync(ConfigStore.Load() ?? new AppConfig())); } catch (Exception ex) { LogService.Current?.Warn("后台环境检查失败：" + ex.Message); }
    }

    private void RefreshBackgroundPreview()
    {
        if (BackgroundPreview is null) return;
        BackgroundPreview.Source = (Window.GetWindow(this) as ShellWindow)?.BackgroundPreviewSource;
        BackgroundPreviewTint.Fill = ThemeService.IsDark ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
        BackgroundPreviewTint.Opacity = BackgroundPreview.Source is null ? 0 :
            ShellWindow.BackgroundTintOpacity(SldDim?.Value ?? 0);
        BackgroundPreviewLabel.Text = BackgroundPreview.Source is null ? "请选择图片" : "背景预览";
    }

    private void ApplyAndSave()
    {
        if (Window.GetWindow(this) is ShellWindow shell)
            shell.ApplyBackground();
        RefreshBackgroundPreview();

        AppServices.SaveSettings();
    }

    // ───────────────────────────── 缓存 ─────────────────────────────

    private async void BtnRefreshCache_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not ShellWindow shell) return;

        var btn = sender as Wpf.Ui.Controls.Button;
        if (btn is not null) btn.IsEnabled = false;

        await shell.PreloadAsync(forceRefresh: true);

        if (btn is not null) btn.IsEnabled = true;
        RefreshCacheText();
        shell.UpdateCacheStatus();
    }

    private void BtnClearCache_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Catalog.ClearAll();
        RefreshCacheText();

        if (Window.GetWindow(this) is ShellWindow shell)
            shell.UpdateCacheStatus();

        AppServices.Log.Info("已清空数据缓存");
    }

    // ───────────────────────────── 存档路径 ─────────────────────────────

    private void BtnChangeDb_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择服务端目录里的 db.json",
            Filter = "db.json|db.json|所有文件|*.*",
            CheckFileExists = true
        };

        if (dlg.ShowDialog() != true) return;

        var cfg = ConfigStore.Load() ?? new AppConfig();
        if (ArchiveDbResolver.SelectionWarning(cfg, dlg.FileName) is { } warning &&
            !AppServices.Dialog.Confirm(Window.GetWindow(this), "存档路径", warning, yes: "仍要使用", no: "取消", danger: true))
            return;

        if (AppServices.Archive.Locate(dlg.FileName))
        {
            AppServices.Settings.DbPath = AppServices.Archive.DbPath!;
            AppServices.SaveSettings();
            DbPathText.Text = AppServices.Archive.DbPath!;
        }
        else
        {
            DbPathText.Text = "定位失败，请确认选择的是 EpinelPS 服务端目录下的 db.json";
        }
    }
}