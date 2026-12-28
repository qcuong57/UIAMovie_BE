namespace UIAMovie.Application.Interfaces;

public interface IEmailTransport
{
    Task SendAsync(string toEmail, string subject, string htmlBody, string? textBody, Guid messageId,
        CancellationToken cancellationToken = default);
}
