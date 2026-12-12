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
        AppServices.Archive.Located += OnDbLocated;
        Loaded += (_, _) => { RefreshPath(); RefreshList(); };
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

    private void RefreshPath()
    {
        var a = AppServices.Archive;
        PathText.Text = a.DbPath is null
            ? "未找到 db.json —— 请用「重新定位」指定服务端目录"
            : $"存档：{a.DbPath}";
    }

    private void RefreshList()
    {
        _items.Clear();
        foreach (var b in AppServices.Archive.List())
            _items.Add(b);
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

        if (AppServices.Archive.Locate(hint))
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

    private void BtnBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = AppServices.Archive.Create(NoteBox.Text ?? "");
            NoteBox.Text = "";
            HintText.Text = "已备份：" + Path.GetFileName(path);
            RefreshList();
        }
        catch (Exception ex)
        {
            HintText.Text = "备份失败：" + ex.Message;
            AppServices.Log.Error("备份失败：" + ex.Message);
        }
    }

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not BackupInfo b)
        {
            HintText.Text = "请先选中一条备份";
            return;
        }

        var r = System.Windows.MessageBox.Show(
            $"将把存档还原到：\n{AppServices.Archive.ServerDir}\n\n还原前会自动备份当前状态。\n\n确定继续？",
            $"还原 {b.FileName}", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r != MessageBoxResult.Yes) return;

        try
        {
            AppServices.Archive.Restore(b);
            HintText.Text = "已还原，建议执行一次「重载数据库」让服务端生效";
            RefreshList();
        }
        catch (Exception ex)
        {
            HintText.Text = "还原失败：" + ex.Message;
            AppServices.Log.Error("还原失败：" + ex.Message);
        }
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
