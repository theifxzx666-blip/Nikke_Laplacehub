using System.Windows;
using Laplacehub.Core;

namespace Laplacehub.Views;

public partial class StartupCard : Window
{
    static readonly string[] Steps = ["定位资源目录", "检查本地环境", "检查版更与补丁", "打开工作台"];
    public sealed record Step(string Name, string Status);

    internal TaskCompletionSource EnterRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public StartupCard()
    {
        InitializeComponent();
        Enter.Click += (_, _) => EnterRequest.TrySetResult();
        VersionText.Text = "v" + SelfUpdateChecker.CurrentVersion;
        ShowProgress(0);
    }

    internal void ShowProgress(int completed)
    {
        Completion.Value = completed;
        StepList.ItemsSource = Steps.Select((name, index) => new Step(name,
            index < completed ? "完成" : index == completed ? "进行中" : "等待"));
        Activity.Visibility = completed < Steps.Length ? Visibility.Visible : Visibility.Collapsed;
        ProgressText.Text = completed < Steps.Length ? $"{completed} / {Steps.Length} 步已完成" : "准备就绪";
    }
}
