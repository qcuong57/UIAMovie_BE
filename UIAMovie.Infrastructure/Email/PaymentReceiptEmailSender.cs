using UIAMovie.Application.Interfaces;
using UIAMovie.Application.DTOs;
using Microsoft.Extensions.Options;
using UIAMovie.Application.Options;

namespace UIAMovie.Infrastructure.Email;

public sealed class PaymentReceiptEmailSender
{
    private readonly IOptionsMonitor<EmailOptions> _options;
    private readonly IEmailTransport _transport;

    public PaymentReceiptEmailSender(IOptionsMonitor<EmailOptions> options, IEmailTransport transport)
    { _options = options; _transport = transport; }

    public async Task SendAsync(PaymentReceiptEmailModel receipt, Guid eventId, CancellationToken cancellationToken)
    {
        await _transport.SendAsync(receipt.ToEmail, PaymentReceiptEmailTemplate.Subject(receipt),
            PaymentReceiptEmailTemplate.RenderHtml(receipt, _options.CurrentValue.SupportEmail),
            PaymentReceiptEmailTemplate.RenderText(receipt), eventId, cancellationToken);
    }
}
