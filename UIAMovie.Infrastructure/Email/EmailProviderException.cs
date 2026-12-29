namespace UIAMovie.Infrastructure.Email;

public sealed class EmailProviderException : Exception
{
    public EmailProviderException(string providerName, string failureCode, bool isTransient, Exception? innerException = null)
        : base($"{providerName} email delivery failed ({failureCode}).", innerException)
    {
        ProviderName = providerName;
        FailureCode = failureCode;
        IsTransient = isTransient;
    }

    public string ProviderName { get; }
    public string FailureCode { get; }
    public bool IsTransient { get; }
}
