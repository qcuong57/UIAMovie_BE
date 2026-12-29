using System.Globalization;
using System.Net;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Infrastructure.Email;

internal static class SubscriptionCancellationEmailTemplate
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public const string Subject = "[UIAMovie] Xác nhận hủy gói Premium";

    public static string RenderHtml(SubscriptionCancellationEmailModel model)
    {
        var name = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(model.RecipientName)
            ? "bạn"
            : model.RecipientName);
        var cancelledAt = model.CancelledAtUtc.AddHours(7).ToString("HH:mm 'ngày' dd/MM/yyyy", Vi);
        return $"""<!doctype html><html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{Subject}</title></head><body style="margin:0;background:#f4f5f7;font-family:Arial,Helvetica,sans-serif;color:#222"><table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background:#f4f5f7;padding:24px 12px"><tr><td align="center"><table role="presentation" width="600" cellspacing="0" cellpadding="0" style="max-width:600px;background:#fff;border-top:4px solid #E50914;border-radius:8px"><tr><td style="padding:28px 36px"><div style="font-size:24px;font-weight:bold;color:#E50914">UIAMovie</div><p style="margin:28px 0 8px;color:#666;font-size:13px;text-transform:uppercase">Thông báo gói Premium</p><h1 style="margin:0 0 16px;font-size:24px">Gói Premium đã được hủy</h1><p>Xin chào <strong>{name}</strong>,</p><p>Yêu cầu hủy gói Premium của bạn đã được xử lý lúc <strong>{cancelledAt} (GMT+7)</strong>. Quyền truy cập Premium đã kết thúc ngay.</p><p>Việc hủy gói không hoàn lại khoản thanh toán đã thực hiện. Bạn có thể đăng ký lại Premium bất cứ lúc nào.</p><p style="margin-top:28px;color:#666;font-size:13px">Đây là email tự động xác nhận thay đổi gói trên tài khoản UIAMovie của bạn.</p></td></tr></table></td></tr></table></body></html>""";
    }

    public static string RenderText(SubscriptionCancellationEmailModel model)
    {
        var name = string.IsNullOrWhiteSpace(model.RecipientName) ? "bạn" : model.RecipientName;
        var cancelledAt = model.CancelledAtUtc.AddHours(7).ToString("HH:mm 'ngày' dd/MM/yyyy", Vi);
        return $"Gói Premium đã được hủy\nXin chào {name},\nYêu cầu hủy gói Premium của bạn đã được xử lý lúc {cancelledAt} (GMT+7). Quyền truy cập Premium đã kết thúc ngay.\nViệc hủy gói không hoàn lại khoản thanh toán đã thực hiện. Bạn có thể đăng ký lại Premium bất cứ lúc nào.";
    }
}
