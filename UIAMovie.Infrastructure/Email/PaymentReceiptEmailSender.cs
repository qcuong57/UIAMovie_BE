using UIAMovie.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Infrastructure.Email;

public sealed class PaymentReceiptEmailSender
{
    private readonly IConfiguration _configuration;
    private readonly IEmailTransport _transport;

    public PaymentReceiptEmailSender(IConfiguration configuration, IEmailTransport transport)
    { _configuration = configuration; _transport = transport; }

    public async Task SendAsync(PaymentReceiptEmailModel receipt, Guid eventId, CancellationToken cancellationToken)
    {
        await _transport.SendAsync(receipt.ToEmail, PaymentReceiptEmailTemplate.Subject(receipt),
            PaymentReceiptEmailTemplate.RenderHtml(receipt, _configuration["Email:SupportEmail"]),
            PaymentReceiptEmailTemplate.RenderText(receipt), eventId, cancellationToken);
    }
}
