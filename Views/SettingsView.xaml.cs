using System.Windows;
using System.Windows.Controls;
using NikkeGm.Core;
using NikkeGm.Data;
using NikkeGm.Services;

namespace NikkeGm.Views;

public partial class SettingsView : UserControl
{
    private bool _loading;

    public SettingsView()
    {
        InitializeComponent();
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
            case ThemeService.System: RbThemeSystem.IsChecked = true; break;
            default: RbThemeDark.IsChecked = true; break;
        }

        TxtImage.Text = string.IsNullOrWhiteSpace(s.BackgroundImage) ? "" : Path.GetFileName(s.BackgroundImage);
        SldBlur.Value = Math.Clamp(s.BackgroundBlur, 0, 40);
        SldDim.Value = Math.Clamp(s.BackgroundDim, 0, 80);
        TxtColor.Text = s.BackgroundColor;

        DbPathText.Text = AppServices.Archive.DbPath ?? "未定位到 db.json";

        UpdatePanels();
        RefreshCacheText();
        _loading = false;
    }

    private void UpdatePanels()
    {
        ImagePanel.Visibility = RbImage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ColorPanel.Visibility = RbSolid.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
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
            : RbThemeSystem.IsChecked == true ? ThemeService.System
            : ThemeService.Dark;

        AppServices.Settings.Theme = mode;
        ThemeService.Apply(mode);

        // 图片背景的底色与纯色背景都要跟着主题走，重算一次
        if (Window.GetWindow(this) is ShellWindow shell)
            shell.ApplyBackground();

        AppServices.SaveSettings();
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
        ApplyAndSave();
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

    private void BtnReset_Click(object sender, RoutedEventArgs e)
    {
        var s = AppServices.Settings;
        s.BackgroundMode = "system";
        s.BackgroundBlur = 18;
        s.BackgroundDim = 45;
        s.BackgroundColor = "#1B1B1F";

        LoadFromSettings();
        ApplyAndSave();
    }

    private void ApplyAndSave()
    {
        if (Window.GetWindow(this) is ShellWindow shell)
            shell.ApplyBackground();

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
