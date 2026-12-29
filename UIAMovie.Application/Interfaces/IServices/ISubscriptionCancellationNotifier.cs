using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.Interfaces.IServices;

public interface ISubscriptionCancellationNotifier
{
    Task EnqueueAsync(SubscriptionCancellationEmailModel model, CancellationToken cancellationToken = default);
}
