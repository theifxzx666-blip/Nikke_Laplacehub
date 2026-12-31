using System.Text.RegularExpressions;

namespace Laplacehub.Core;

/// <summary>
/// 选优（hosts 测速）进度协议：<c>[42%] 文案</c>。
/// 选优过程现在覆盖「准备候选 → 探测域名」两个阶段，整体 0–100% 由
/// <see cref="HostPlanBuilder"/> 统一算好；界面只认这一种格式，不再自己猜 n/N。
/// </summary>
public static class HostPlanProgress
{
    static readonly Regex Pattern = new(@"^\[(\d{1,3})%\]\s*(.*)$", RegexOptions.Compiled);

    public static string Format(int percent, string message) =>
        $"[{Math.Clamp(percent, 0, 100)}%] {message}";

    public static bool TryParse(string? message, out int percent, out string text)
    {
        percent = 0;
        text = message ?? "";
        if (string.IsNullOrEmpty(text)) return false;
        var m = Pattern.Match(text);
        if (!m.Success) return false;
        percent = Math.Clamp(int.Parse(m.Groups[1].Value), 0, 100);
        text = m.Groups[2].Value;
        return true;
    }
}
