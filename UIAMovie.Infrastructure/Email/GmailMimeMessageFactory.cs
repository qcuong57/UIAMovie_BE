using System.Text;
using MimeKit;

namespace UIAMovie.Infrastructure.Email;

public static class GmailMimeMessageFactory
{
    public static string CreateRaw(string senderName, string senderEmail, string toEmail, string subject,
        string htmlBody, string? textBody, Guid? messageId = null)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(senderName, senderEmail));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        if (messageId.HasValue) message.MessageId = $"{messageId.Value:N}@uiamovie";
        message.Body = new BodyBuilder { HtmlBody = htmlBody, TextBody = textBody }.ToMessageBody();

        return Convert.ToBase64String(Encoding.UTF8.GetBytes(message.ToString()))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
