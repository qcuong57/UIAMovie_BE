namespace UIAMovie.Application.Options;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string DefaultProvider { get; set; } = EmailProviderNames.Resend;
    public string SupportEmail { get; set; } = string.Empty;
    public EmailProvidersOptions Providers { get; set; } = new();
}

public sealed class EmailProvidersOptions
{
    public GmailEmailOptions Gmail { get; set; } = new();
    public ResendEmailOptions Resend { get; set; } = new();
}

public sealed class GmailEmailOptions
{
    public bool Enabled { get; set; }
    public string SenderName { get; set; } = "UIAMovie";
    public string SenderEmail { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
}

public sealed class ResendEmailOptions
{
    public bool Enabled { get; set; } = true;
    public string SenderName { get; set; } = "UIAMovie";
    public string SenderEmail { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
}

public static class EmailProviderNames
{
    public const string Gmail = "Gmail";
    public const string Resend = "Resend";
}
