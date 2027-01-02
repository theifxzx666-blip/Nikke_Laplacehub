using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;
using Laplacehub.Data;

namespace Laplacehub.Views;

public partial class ArchiveView : UserControl
{
    private readonly ObservableCollection<BackupInfo> _items = [];

    public ArchiveView()
    {
        InitializeComponent();
        Grid.ItemsSource = _items;
        Loaded += (_, _) =>
        {
            var path = ConfigStore.Load()?.DbPath;
            if (AppServices.Archive.DbPath is null && File.Exists(path))
                AppServices.Archive.Locate(path, scanDrives: false);
            AppServices.Archive.Located += OnDbLocated;
            RefreshPath();
            RefreshList();
        };
        Unloaded += (_, _) => AppServices.Archive.Located -= OnDbLocated;
    }

    /// <summary>后台补扫找到 db.json 后刷新路径与列表（事件可能来自后台线程）。</summary>
    private void OnDbLocated()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => { RefreshPath(); RefreshList(); });
            return;
        }
        RefreshPath();
        RefreshList();
    }

    private async void RefreshPath()
    {
        var a = AppServices.Archive;
        PathText.Text = a.DbPath is null
            ? "未找到 db.json —— 请用「重新定位」指定服务端目录"
            : $"存档：{a.DbPath}";
        ArchiveHero.SetResourceReference(TagProperty, "Lap03");
        string? path = a.DbPath;
        SeedInfo.Text = "正在核对存档…";
        try
        {
            var starter = await Task.Run(() => StarterSave.Read(path));
            if (a.DbPath != path) return;
            SeedInfo.Text = starter is null ? "使用自有存档时，请用自己的账号登录。"
                : $"内置存档  ·  {starter.Account}  ·  本机登录页会在账号和密码留空时自动填入初始值。";
        }
        catch (Exception ex) { SeedInfo.Text = "存档暂时无法读取：" + ex.Message; }
    }

    private void RefreshList()
    {
        _items.Clear();
        foreach (var b in AppServices.Archive.List())
            _items.Add(b);
    }

    private void OpenLogin_Click(object sender, RoutedEventArgs e)
    {
        new LoginWindow() { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void BtnLocate_Click(object sender, RoutedEventArgs e)
    {
        // 让用户直接指目录：用 FolderBrowserDialog 太重，这里用简单的路径输入
        string? hint = null;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择服务端目录里的 db.json",
            Filter = "db.json|db.json|所有文件|*.*",
            CheckFileExists = true
        };

        if (!string.IsNullOrWhiteSpace(AppServices.Settings.DbPath))
        {
            try { dlg.InitialDirectory = Path.GetDirectoryName(AppServices.Settings.DbPath); }
            catch { /* 路径无效就忽略 */ }
        }

        if (dlg.ShowDialog() == true) hint = dlg.FileName;

        if (hint is null) return;
        if (ArchiveDbResolver.SelectionWarning(ConfigStore.Load(), hint) is { } warning &&
            !AppServices.Dialog.Confirm(Window.GetWindow(this), "存档路径", warning, yes: "仍要使用", no: "取消", danger: true))
            return;

        if (Path.GetFileName(hint).Equals("db.json", StringComparison.OrdinalIgnoreCase) && File.Exists(hint) && AppServices.Archive.Locate(hint, scanDrives: false))
        {
            AppServices.Settings.DbPath = AppServices.Archive.DbPath!;
            AppServices.SaveSettings();
            RefreshPath();
            RefreshList();
        }
        else
        {
            HintText.Text = "定位失败，请确认选择的是 EpinelPS 服务端目录下的 db.json";
        }
    }

    private async void BtnBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            IsEnabled = false;
            HintText.Text = "正在备份并校验存档…";
            var note = NoteBox.Text ?? "";
            string path = await Task.Run(() => AppServices.Archive.Create(note));
            NoteBox.Text = "";
            ArchiveHero.SetResourceReference(TagProperty, "Lap16");
            HintText.Text = "已备份：" + Path.GetFileName(path);
            RefreshList();
        }
        catch (Exception ex)
        {
            ArchiveHero.SetResourceReference(TagProperty, "Lap26");
            HintText.Text = "备份失败：" + ex.Message;
            AppServices.Log.Error("备份失败：" + ex.Message);
        }
        finally { IsEnabled = true; }
    }

    private async void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not BackupInfo b)
        {
            HintText.Text = "请先选中一条备份";
            return;
        }

        if (!AppServices.Dialog.Confirm(Window.GetWindow(this),
            $"还原 {b.FileName}",
            $"将把存档还原到：\n{AppServices.Archive.ServerDir}\n\n还原前会自动备份当前状态。\n\n确定继续？",
            danger: true)) return;

        try
        {
            IsEnabled = false;
            HintText.Text = "正在校验备份并还原…";
            await Task.Run(() =>
            {
                if (ServerHost.FindRunning(ConfigStore.Load() ?? new AppConfig()) is not null)
                    throw new InvalidOperationException("请先停止服务端，再还原存档。");
                AppServices.Archive.Restore(b);
            });
            HintText.Text = "还原完成。重新启动服务端后读取恢复的进度。";
            RefreshPath();
            ArchiveHero.SetResourceReference(TagProperty, "Lap02");
            RefreshList();
        }
        catch (Exception ex)
        {
            ArchiveHero.SetResourceReference(TagProperty, "Lap26");
            HintText.Text = "还原失败：" + ex.Message;
            AppServices.Log.Error("还原失败：" + ex.Message);
        }
        finally { IsEnabled = true; }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not BackupInfo b)
        {
            HintText.Text = "请先选中一条备份";
            return;
        }

        try
        {
            AppServices.Archive.Delete(b);
            HintText.Text = "已移入回收站：" + b.FileName;
            RefreshList();
        }
        catch (Exception ex)
        {
            HintText.Text = "删除失败：" + ex.Message;
        }
    }

    private void BtnOpenBackup_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not BackupInfo b)
        {
            HintText.Text = "请先选中一条备份";
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = b.Path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            HintText.Text = "打开失败：" + ex.Message;
        }
    }

    private void BtnOpenServerDir_Click(object sender, RoutedEventArgs e) => AppServices.Archive.OpenServerDir();

    private void BtnOpenArchiveDir_Click(object sender, RoutedEventArgs e) => AppServices.Archive.OpenArchiveDir();
}
