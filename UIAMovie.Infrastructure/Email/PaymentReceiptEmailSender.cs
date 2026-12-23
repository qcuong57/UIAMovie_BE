using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using MimeKit;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Infrastructure.Email;

public sealed class PaymentReceiptEmailSender
{
    private readonly IConfiguration _configuration;

    public PaymentReceiptEmailSender(IConfiguration configuration) => _configuration = configuration;

    public async Task SendAsync(PaymentReceiptEmailModel receipt, Guid eventId, CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_configuration["Email:SenderName"], _configuration["Email:SenderEmail"]));
        message.To.Add(MailboxAddress.Parse(receipt.ToEmail));
        message.MessageId = $"{eventId:N}@uiamovie";
        message.Subject = PaymentReceiptEmailTemplate.Subject(receipt);
        message.Body = new Multipart("alternative")
        {
            new TextPart("plain") { Text = PaymentReceiptEmailTemplate.RenderText(receipt) },
            new TextPart("html") { Text = PaymentReceiptEmailTemplate.RenderHtml(receipt, _configuration["Email:SupportEmail"]) }
        };
        using var client = new SmtpClient();
        await client.ConnectAsync(_configuration["Email:SmtpHost"], int.Parse(_configuration["Email:SmtpPort"]!), SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_configuration["Email:Username"], _configuration["Email:Password"], cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
