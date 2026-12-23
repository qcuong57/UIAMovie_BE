namespace UIAMovie.Application.Interfaces;

public interface IEmailQueue
{
    Task EnqueueOtpEmailAsync(string kind, string email, string otp, CancellationToken cancellationToken = default);
}
