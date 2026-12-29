namespace UIAMovie.Application.Interfaces;

public interface IEmailProviderTransport : IEmailTransport
{
    string ProviderName { get; }
}
