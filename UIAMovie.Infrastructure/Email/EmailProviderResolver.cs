using Microsoft.Extensions.Options;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Options;

namespace UIAMovie.Infrastructure.Email;

public sealed class EmailProviderResolver : IEmailTransport
{
    private readonly IReadOnlyDictionary<string, IEmailProviderTransport> _providers;
    private readonly IOptionsMonitor<EmailOptions> _options;

    public EmailProviderResolver(IEnumerable<IEmailProviderTransport> providers, IOptionsMonitor<EmailOptions> options)
    {
        _providers = providers.ToDictionary(x => x.ProviderName, StringComparer.OrdinalIgnoreCase);
        _options = options;
    }

    public Task SendAsync(string toEmail, string subject, string htmlBody, string? textBody, Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var options = _options.CurrentValue;
        if (!_providers.TryGetValue(options.DefaultProvider, out var provider))
            throw new InvalidOperationException("The selected email provider is not registered.");

        var enabled = options.DefaultProvider.Equals(EmailProviderNames.Gmail, StringComparison.OrdinalIgnoreCase)
            ? options.Providers.Gmail.Enabled
            : options.Providers.Resend.Enabled;
        if (!enabled)
            throw new InvalidOperationException("The selected email provider is disabled.");

        return provider.SendAsync(toEmail, subject, htmlBody, textBody, messageId, cancellationToken);
    }
}
