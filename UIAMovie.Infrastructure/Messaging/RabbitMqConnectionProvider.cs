using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using UIAMovie.Application.Options;

namespace UIAMovie.Infrastructure.Messaging;

public sealed class RabbitMqConnectionProvider : IAsyncDisposable
{
    private readonly RabbitMqOptions _options;
    private IConnection? _connection;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public RabbitMqConnectionProvider(IOptions<RabbitMqOptions> options)
    {
        _options = options.Value;
    }

    public bool IsConfigured => Uri.TryCreate(_options.Uri, UriKind.Absolute, out var uri)
        && uri.Scheme == "amqps"
        && !string.IsNullOrWhiteSpace(uri.UserInfo)
        && !string.IsNullOrWhiteSpace(uri.Host);

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (_connection is { IsOpen: true }) return _connection;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true }) return _connection;
            if (!IsConfigured || !Uri.TryCreate(_options.Uri, UriKind.Absolute, out var uri))
                throw new InvalidOperationException("RabbitMq:Uri must be a valid CloudAMQP amqps URI.");

            var factory = new ConnectionFactory { Uri = uri, AutomaticRecoveryEnabled = true };
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync();
        _gate.Dispose();
    }
}
