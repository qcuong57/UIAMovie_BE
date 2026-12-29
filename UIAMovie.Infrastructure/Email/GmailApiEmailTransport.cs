using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Gmail.v1;
using Google.Apis.Services;
using Microsoft.Extensions.Options;
using Google;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Options;
using GmailMessage = Google.Apis.Gmail.v1.Data.Message;

namespace UIAMovie.Infrastructure.Email;

public sealed class GmailApiEmailTransport : IEmailProviderTransport
{
    private readonly IOptionsMonitor<EmailOptions> _options;

    public GmailApiEmailTransport(IOptionsMonitor<EmailOptions> options) => _options = options;

    public string ProviderName => EmailProviderNames.Gmail;

    public async Task SendAsync(string toEmail, string subject, string htmlBody, string? textBody, Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var settings = _options.CurrentValue.Providers.Gmail;
        var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = new ClientSecrets { ClientId = settings.ClientId, ClientSecret = settings.ClientSecret },
            Scopes = [GmailService.Scope.GmailSend]
        });
        var credential = new UserCredential(flow, settings.SenderEmail,
            new TokenResponse { RefreshToken = settings.RefreshToken });

        using var service = new GmailService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "UIAMovie"
        });

        var raw = GmailMimeMessageFactory.CreateRaw(settings.SenderName, settings.SenderEmail,
            toEmail, subject, htmlBody, textBody, messageId);
        try
        {
            await service.Users.Messages.Send(new GmailMessage { Raw = raw }, "me").ExecuteAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException ex)
        {
            throw new EmailProviderException(ProviderName, "request_timeout", true, ex);
        }
        catch (TokenResponseException ex)
        {
            throw GmailApiErrorClassifier.FromOAuthFailure(ex.Error?.Error, ex);
        }
        catch (GoogleApiException ex)
        {
            throw GmailApiErrorClassifier.FromApiFailure(ex.HttpStatusCode,
                ex.Error?.Errors?.Select(error => error.Reason), ex);
        }
        catch (HttpRequestException ex)
        {
            throw new EmailProviderException(ProviderName, "network_error", true, ex);
        }
    }
}
