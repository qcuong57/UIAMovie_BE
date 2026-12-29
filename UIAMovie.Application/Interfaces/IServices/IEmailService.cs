// UIAMovie.Application/Interfaces/IEmailService.cs
namespace UIAMovie.Application.Interfaces;

using UIAMovie.Application.DTOs;

public interface IEmailService
{
    Task SendOtpEmailAsync(string toEmail, string otp, Guid messageId, CancellationToken cancellationToken = default);
    Task SendResetPasswordEmailAsync(string toEmail, string otp, Guid messageId, CancellationToken cancellationToken = default);
    Task SendRegisterOtpEmailAsync(string toEmail, string otp, Guid messageId, CancellationToken cancellationToken = default);
}
