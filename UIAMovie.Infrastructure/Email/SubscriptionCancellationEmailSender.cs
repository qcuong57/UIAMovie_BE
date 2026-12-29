using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces;

namespace UIAMovie.Infrastructure.Email;

public sealed class SubscriptionCancellationEmailSender
{
    private readonly IEmailTransport _transport;

    public SubscriptionCancellationEmailSender(IEmailTransport transport) => _transport = transport;

    public Task SendAsync(SubscriptionCancellationEmailModel model, Guid eventId, CancellationToken cancellationToken) =>
        _transport.SendAsync(model.ToEmail, SubscriptionCancellationEmailTemplate.Subject,
            SubscriptionCancellationEmailTemplate.RenderHtml(model),
            SubscriptionCancellationEmailTemplate.RenderText(model), eventId, cancellationToken);
}
