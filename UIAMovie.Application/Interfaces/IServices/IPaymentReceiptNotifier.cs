// UIAMovie.Application/Interfaces/IServices/IPaymentReceiptNotifier.cs
using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.Interfaces.IServices;

/// <summary>
/// Ghi event biên nhận vào Outbox dùng chung DbContext với xác nhận payment.
/// </summary>
public interface IPaymentReceiptNotifier
{
    Task EnqueueAsync(PaymentReceiptEmailModel model, CancellationToken cancellationToken = default);
}
