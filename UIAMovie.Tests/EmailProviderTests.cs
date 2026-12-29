using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Options;
using UIAMovie.Infrastructure.Email;

namespace UIAMovie.Tests;

public sealed class EmailProviderTests
{
    [TestCase(EmailProviderNames.Gmail)]
    [TestCase(EmailProviderNames.Resend)]
    public async Task Resolver_uses_the_configured_enabled_provider(string providerName)
    {
        var options = ValidOptions(providerName);
        var gmail = new StubEmailProvider(EmailProviderNames.Gmail);
        var resend = new StubEmailProvider(EmailProviderNames.Resend);
        var resolver = new EmailProviderResolver([gmail, resend], new StaticOptionsMonitor<EmailOptions>(options));

        await resolver.SendAsync("to@example.com", "subject", "<p>body</p>", null, Guid.NewGuid());

        Assert.That(gmail.SendCount, Is.EqualTo(providerName == EmailProviderNames.Gmail ? 1 : 0));
        Assert.That(resend.SendCount, Is.EqualTo(providerName == EmailProviderNames.Resend ? 1 : 0));
    }

    [Test]
    public void Resolver_rejects_a_disabled_selected_provider()
    {
        var options = ValidOptions(EmailProviderNames.Gmail);
        options.Providers.Gmail.Enabled = false;
        var resolver = new EmailProviderResolver(
            [new StubEmailProvider(EmailProviderNames.Gmail)], new StaticOptionsMonitor<EmailOptions>(options));

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            resolver.SendAsync("to@example.com", "subject", "body", null, Guid.NewGuid()));
    }

    [Test]
    public void Options_validation_does_not_require_credentials_for_an_unselected_provider()
    {
        var options = ValidOptions(EmailProviderNames.Resend);
        options.Providers.Gmail.Enabled = false;
        options.Providers.Gmail.ClientSecret = string.Empty;
        options.Providers.Gmail.RefreshToken = string.Empty;

        var result = new EmailOptionsValidator().Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.False);
    }

    [Test]
    public void Gmail_selection_does_not_require_resend_credentials()
    {
        var options = ValidOptions(EmailProviderNames.Gmail);
        options.Providers.Resend.Enabled = false;
        options.Providers.Resend.SenderEmail = string.Empty;
        options.Providers.Resend.ApiKey = string.Empty;

        var result = new EmailOptionsValidator().Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.False);
    }

    [Test]
    public void Options_validation_rejects_unsupported_provider()
    {
        var options = ValidOptions("Unsupported");

        var result = new EmailOptionsValidator().Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
    }

    [Test]
    public void Options_validation_rejects_incomplete_selected_gmail_configuration()
    {
        var options = ValidOptions(EmailProviderNames.Gmail);
        options.Providers.Gmail.RefreshToken = string.Empty;

        var result = new EmailOptionsValidator().Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Does.Contain("Email:Providers:Gmail:RefreshToken is required."));
    }

    [TestCase(HttpStatusCode.Forbidden, "rateLimitExceeded", true, "http_403_rateLimitExceeded")]
    [TestCase(HttpStatusCode.Forbidden, "insufficientPermissions", false, "http_403_insufficientPermissions")]
    [TestCase((HttpStatusCode)429, null, true, "http_429")]
    public void Gmail_api_error_mapping_distinguishes_transient_failures(HttpStatusCode statusCode,
        string? reason, bool transient, string failureCode)
    {
        var exception = GmailApiErrorClassifier.FromApiFailure(statusCode,
            reason is null ? null : [reason]);

        Assert.That(exception.IsTransient, Is.EqualTo(transient));
        Assert.That(exception.FailureCode, Is.EqualTo(failureCode));
    }

    [Test]
    public void Gmail_api_error_mapping_does_not_persist_unsafe_reason_text()
    {
        var exception = GmailApiErrorClassifier.FromApiFailure(HttpStatusCode.Forbidden,
            ["recipient@example.com"]);

        Assert.That(exception.FailureCode, Is.EqualTo("http_403"));
    }

    [Test]
    public void Gmail_revoked_refresh_token_is_permanent()
    {
        var exception = GmailApiErrorClassifier.FromOAuthFailure("invalid_grant");

        Assert.That(exception.FailureCode, Is.EqualTo("oauth_invalid_grant"));
        Assert.That(exception.IsTransient, Is.False);
    }

    [Test]
    public void Gmail_honors_cancellation_before_sending()
    {
        var transport = new GmailApiEmailTransport(new StaticOptionsMonitor<EmailOptions>(ValidOptions(EmailProviderNames.Gmail)));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.CatchAsync<OperationCanceledException>(() =>
            transport.SendAsync("recipient@example.com", "Receipt", "<p>receipt</p>", null, Guid.NewGuid(), cancellation.Token));
    }

    [Test]
    public async Task Subscription_cancellation_sender_sends_confirmation_to_the_user()
    {
        var transport = new StubEmailProvider(EmailProviderNames.Gmail);
        var sender = new SubscriptionCancellationEmailSender(transport);
        var eventId = Guid.NewGuid();
        var model = new SubscriptionCancellationEmailModel("user@example.com", "Quốc Cường",
            new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));

        await sender.SendAsync(model, eventId, CancellationToken.None);

        Assert.That(transport.SendCount, Is.EqualTo(1));
        Assert.That(transport.LastRecipient, Is.EqualTo("user@example.com"));
        Assert.That(transport.LastSubject, Does.Contain("hủy gói Premium"));
        Assert.That(transport.LastHtml, Does.Contain("Quốc Cường"));
        Assert.That(transport.LastText, Does.Contain("Quyền truy cập Premium đã kết thúc ngay"));
        Assert.That(transport.LastMessageId, Is.EqualTo(eventId));
    }

    [Test]
    public async Task Resend_sends_expected_payload_and_idempotency_key()
    {
        var handler = new RecordingHandler((request, body) =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.RequestUri?.AbsolutePath, Is.EqualTo("/emails"));
            Assert.That(request.Headers.Authorization?.Scheme, Is.EqualTo("Bearer"));
            Assert.That(request.Headers.Authorization?.Parameter, Is.EqualTo("test-key"));
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            Assert.That(root.GetProperty("from").GetString(), Is.EqualTo("UIAMovie <sender@example.com>"));
            Assert.That(root.GetProperty("to")[0].GetString(), Is.EqualTo("recipient@example.com"));
            Assert.That(root.GetProperty("subject").GetString(), Is.EqualTo("Receipt"));
            Assert.That(root.GetProperty("html").GetString(), Is.EqualTo("<p>receipt</p>"));
            Assert.That(root.TryGetProperty("text", out _), Is.False);
        });
        var transport = new ResendEmailTransport(new HttpClient(handler) { BaseAddress = new Uri("https://api.resend.com/") },
            new StaticOptionsMonitor<EmailOptions>(ValidOptions(EmailProviderNames.Resend)));
        var messageId = Guid.NewGuid();

        await transport.SendAsync("recipient@example.com", "Receipt", "<p>receipt</p>", null, messageId);

        Assert.That(handler.IdempotencyKey, Is.EqualTo(messageId.ToString("N")));
    }

    [TestCase(HttpStatusCode.Forbidden, false)]
    [TestCase((HttpStatusCode)429, true)]
    public void Resend_maps_provider_status_to_delivery_retry_policy(HttpStatusCode statusCode, bool transient)
    {
        var transport = new ResendEmailTransport(
            new HttpClient(new StaticResponseHandler(statusCode)) { BaseAddress = new Uri("https://api.resend.com/") },
            new StaticOptionsMonitor<EmailOptions>(ValidOptions(EmailProviderNames.Resend)));

        var exception = Assert.ThrowsAsync<EmailProviderException>(() =>
            transport.SendAsync("recipient@example.com", "Receipt", "<p>receipt</p>", null, Guid.NewGuid()));

        Assert.That(exception!.FailureCode, Is.EqualTo($"http_{(int)statusCode}"));
        Assert.That(exception.IsTransient, Is.EqualTo(transient));
    }

    [Test]
    public void Resend_honors_cancellation()
    {
        var transport = new ResendEmailTransport(
            new HttpClient(new StaticResponseHandler(HttpStatusCode.OK)) { BaseAddress = new Uri("https://api.resend.com/") },
            new StaticOptionsMonitor<EmailOptions>(ValidOptions(EmailProviderNames.Resend)));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.CatchAsync<OperationCanceledException>(() =>
            transport.SendAsync("recipient@example.com", "Receipt", "<p>receipt</p>", null, Guid.NewGuid(), cancellation.Token));
    }

    [Test]
    public void Gmail_message_is_mime_and_base64url_encoded_with_both_body_types()
    {
        var raw = GmailMimeMessageFactory.CreateRaw("UIAMovie", "sender@gmail.com", "recipient@example.com",
            "Receipt", "<html><head><meta charset=\"utf-8\"></head><body><p>Thanh toán thành công</p></body></html>",
            "Thanh toán thành công", Guid.Parse("36ed6b5c-d434-43ae-b08e-0adbc3e19736"));
        var standardBase64 = raw.Replace('-', '+').Replace('_', '/');
        standardBase64 = standardBase64.PadRight((standardBase64.Length + 3) / 4 * 4, '=');
        using var stream = new MemoryStream(Convert.FromBase64String(standardBase64));
        var message = MimeMessage.Load(stream);

        Assert.That(raw, Does.Not.Contain("+"));
        Assert.That(raw, Does.Not.Contain("/"));
        Assert.That(raw, Does.Not.Contain("="));
        Assert.That(message.From.Mailboxes.Single().Address, Is.EqualTo("sender@gmail.com"));
        Assert.That(message.To.Mailboxes.Single().Address, Is.EqualTo("recipient@example.com"));
        Assert.That(message.Subject, Is.EqualTo("Receipt"));
        Assert.That(message.MessageId, Is.EqualTo("36ed6b5cd43443aeb08e0adbc3e19736@uiamovie"));
        Assert.That(message.GetTextBody(TextFormat.Html), Does.Contain("Thanh toán thành công"));
        Assert.That(message.GetTextBody(TextFormat.Plain), Does.Contain("Thanh toán thành công"));
        Assert.That(message.BodyParts.OfType<TextPart>().All(part => part.ContentType.Charset == "utf-8"), Is.True);
    }

    private static EmailOptions ValidOptions(string providerName) => new()
    {
        DefaultProvider = providerName,
        Providers = new EmailProvidersOptions
        {
            Gmail = new GmailEmailOptions
            {
                Enabled = true,
                SenderEmail = "sender@gmail.com",
                ClientId = "client-id",
                ClientSecret = "client-secret",
                RefreshToken = "refresh-token"
            },
            Resend = new ResendEmailOptions
            {
                Enabled = true,
                SenderEmail = "sender@example.com",
                ApiKey = "test-key"
            }
        }
    };

    private sealed class StubEmailProvider(string providerName) : IEmailProviderTransport
    {
        public string ProviderName { get; } = providerName;
        public int SendCount { get; private set; }
        public string? LastRecipient { get; private set; }
        public string? LastSubject { get; private set; }
        public string? LastHtml { get; private set; }
        public string? LastText { get; private set; }
        public Guid? LastMessageId { get; private set; }
        public Task SendAsync(string toEmail, string subject, string htmlBody, string? textBody, Guid messageId,
            CancellationToken cancellationToken = default)
        {
            SendCount++;
            LastRecipient = toEmail;
            LastSubject = subject;
            LastHtml = htmlBody;
            LastText = textBody;
            LastMessageId = messageId;
            return Task.CompletedTask;
        }
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T> where T : class
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class RecordingHandler(Action<HttpRequestMessage, string> assert) : HttpMessageHandler
    {
        public string? IdempotencyKey { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            IdempotencyKey = request.Headers.GetValues("Idempotency-Key").Single();
            assert(request, await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class StaticResponseHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode));
    }
}
