using System.Windows;
using Laplacehub.Services;
using Wpf.Ui.Controls;

namespace Laplacehub.Views;

public partial class BatchLevelWindow : FluentWindow
{
    public int Level => (int)(LvBox.Value ?? 0);

    public BatchLevelWindow(int currentLevel)
    {
        InitializeComponent();
        BackdropService.Apply(this);
        LvBox.Value = currentLevel;
        ScopeText.Text = "把选中装备的等级统一设为下面的值。";
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
