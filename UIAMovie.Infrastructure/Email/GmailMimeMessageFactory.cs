using System.IO;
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
        var htmlPart = CreateTextPart("html", htmlBody);
        if (textBody is null)
        {
            message.Body = htmlPart;
        }
        else
        {
            var alternative = new Multipart("alternative")
            {
                CreateTextPart("plain", textBody),
                htmlPart
            };
            message.Body = alternative;
        }

        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return Convert.ToBase64String(stream.ToArray())
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static TextPart CreateTextPart(string subtype, string text)
    {
        var part = new TextPart(subtype)
        {
            ContentTransferEncoding = ContentEncoding.QuotedPrintable,
            Text = text
        };
        part.ContentType.Charset = "utf-8";
        return part;
    }
}
