using System.Net.Mail;
using Microsoft.Extensions.Options;
using UIAMovie.Application.Options;

namespace UIAMovie.Infrastructure.Email;

public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        if (options is null || string.IsNullOrWhiteSpace(options.DefaultProvider))
            return ValidateOptionsResult.Fail("Email:DefaultProvider must be Gmail or Resend.");
        if (options.Providers is null)
            return ValidateOptionsResult.Fail("Email:Providers is required.");

        if (string.Equals(options.DefaultProvider, EmailProviderNames.Gmail, StringComparison.OrdinalIgnoreCase))
        {
            var gmail = options.Providers.Gmail;
            var errors = new List<string>();
            if (!gmail.Enabled) errors.Add("Email:Providers:Gmail:Enabled must be true when Gmail is selected.");
            ValidateSender(gmail.SenderName, gmail.SenderEmail, "Email:Providers:Gmail", errors);
            Require(gmail.ClientId, "Email:Providers:Gmail:ClientId", errors);
            Require(gmail.ClientSecret, "Email:Providers:Gmail:ClientSecret", errors);
            Require(gmail.RefreshToken, "Email:Providers:Gmail:RefreshToken", errors);
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }

        if (string.Equals(options.DefaultProvider, EmailProviderNames.Resend, StringComparison.OrdinalIgnoreCase))
        {
            var resend = options.Providers.Resend;
            var errors = new List<string>();
            if (!resend.Enabled) errors.Add("Email:Providers:Resend:Enabled must be true when Resend is selected.");
            ValidateSender(resend.SenderName, resend.SenderEmail, "Email:Providers:Resend", errors);
            Require(resend.ApiKey, "Email:Providers:Resend:ApiKey", errors);
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }

        return ValidateOptionsResult.Fail("Email:DefaultProvider must be Gmail or Resend.");
    }

    private static void ValidateSender(string senderName, string senderEmail, string path, ICollection<string> errors)
    {
        Require(senderName, $"{path}:SenderName", errors);
        if (string.IsNullOrWhiteSpace(senderEmail) || !MailAddress.TryCreate(senderEmail, out _))
            errors.Add($"{path}:SenderEmail must be a valid email address.");
    }

    private static void Require(string value, string path, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) errors.Add($"{path} is required.");
    }
}
