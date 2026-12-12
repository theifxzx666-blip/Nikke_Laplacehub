using Laplacehub.Core;

namespace Laplacehub.Services;

/// <summary>一个邮件附件，对应服务端 <c>NetMailRewardItem</c>（RewardType / RewardId / RewardValue）。</summary>
public readonly record struct MailAttachment(int RewardType, int Id, int Count);

public sealed record MailSendResult(int OkMails, int FailMails, int TotalAttachments);

/// <summary>
/// 邮件发放。服务端 <c>send-mail</c> 的 p2 是管道分隔（控制器里单独分支，不走 ToArgs），
/// 且控制器直接 <c>Split('|')</c> 取前 4 段 —— 所以标题/正文里的 <c>|</c> 必须替换掉，否则会切错字段。
/// </summary>
public static class MailService
{
    /// <summary>单封邮件的附件上限。客户端邮件详情是一页一页翻的，塞太多显示很难受。</summary>
    public const int MaxAttachmentsPerMail = 20;

    /// <summary>把标题/正文里的竖线换掉，避免破坏管道分隔。</summary>
    public static string Clean(string? text) => (text ?? "").Replace('|', '｜');

    /// <summary>拼 <c>type-id-count,type-id-count</c>。</summary>
    public static string BuildAttachmentString(IEnumerable<MailAttachment> attachments)
        => string.Join(",", attachments
            .Where(a => a.Count > 0 && a.Id > 0)
            .Select(a => $"{a.RewardType}-{a.Id}-{a.Count}"));

    /// <summary>按每封上限切批；不足一封时返回单批。</summary>
    public static List<List<MailAttachment>> Batch(
        IReadOnlyList<MailAttachment> attachments, int maxPerMail = MaxAttachmentsPerMail)
    {
        var batches = new List<List<MailAttachment>>();
        if (attachments.Count == 0) return batches;

        int size = maxPerMail < 1 ? 1 : maxPerMail;
        for (int i = 0; i < attachments.Count; i += size)
            batches.Add(attachments.Skip(i).Take(size).ToList());
        return batches;
    }

    /// <summary>
    /// 拼 send-mail 的 p2：<c>senderId|title|content|validDays|attachments</c>。
    /// 控制器是直接 <c>Split('|')</c> 取前 4 段，所以字段数必须恒为 5、标题正文不能含竖线。
    /// </summary>
    public static string BuildP2(
        int senderId, string title, string content, int validDays,
        IEnumerable<MailAttachment> attachments)
        => $"{senderId}|{Clean(title)}|{Clean(content)}|{Math.Clamp(validDays, 1, 365)}|{BuildAttachmentString(attachments)}";

    /// <summary>发送（自动分批）。一封都发不出去时 OkMails = 0。</summary>
    public static async Task<MailSendResult> SendAsync(
        SessionService session,
        int senderId,
        string title,
        string content,
        int validDays,
        IReadOnlyList<MailAttachment> attachments)
    {
        var batches = Batch(attachments);
        if (batches.Count == 0) return new MailSendResult(0, 0, 0);

        string subject = Clean(title);
        string body = Clean(content);
        int days = Math.Clamp(validDays, 1, 365);
        int sender = senderId <= 0 ? 99 : senderId;

        int ok = 0, fail = 0;

        for (int i = 0; i < batches.Count; i++)
        {
            // 分批时在标题后加序号，方便在邮箱里对照
            string t = batches.Count == 1 ? subject : $"{subject}（{i + 1}/{batches.Count}）";
            string p2 = BuildP2(sender, t, body, days, batches[i]);

            if (await session.RunAsync("send-mail", p2: p2)) ok++; else fail++;
        }

        return new MailSendResult(ok, fail, attachments.Count);
    }
}
