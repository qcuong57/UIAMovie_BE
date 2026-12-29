namespace UIAMovie.Application.DTOs;

public sealed record SubscriptionCancellationEmailModel(
    string ToEmail,
    string RecipientName,
    DateTime CancelledAtUtc);
