// UIAMovie.Application/DTOs/TelemetryDTOs.cs
namespace UIAMovie.Application.DTOs;

public class TelemetryBatchDTO
{
    public List<PlayerSessionDTO>? Sessions { get; set; }
    public List<WebVitalDTO>? Vitals { get; set; }
    public List<ClientApiTimingDTO>? ApiTimings { get; set; }
}

/// <summary>Một bản tổng kết cho MỘT phiên xem (gửi bằng sendBeacon lúc pagehide).</summary>
public class PlayerSessionDTO
{
    public Guid? ContentId { get; set; }
    public string? Kind { get; set; }        // movie | episode
    public string? Platform { get; set; }    // mse | native
    public string? Device { get; set; }      // mobile | desktop
    public string? Browser { get; set; }     // chrome | firefox | safari | edge | opera | other
    public int? Quality { get; set; }        // chiều cao px của level dùng nhiều nhất
    public double? StartupMs { get; set; }   // Play → frame đầu của PHIM (không gồm quảng cáo)
    public double? AdMs { get; set; }        // Play → quảng cáo đầu phát
    public int StallCount { get; set; }
    public double StallMs { get; set; }
    public double WatchSeconds { get; set; } // thời gian xem nội dung chính
    public int LevelSwitches { get; set; }
    public double? FragTtfbMs { get; set; }  // trung bình TTFB segment (chỉ MSE)
    public int LinkRejected { get; set; }
    public int RecoveryOk { get; set; }
    public int RecoveryFail { get; set; }
    public List<string>? Errors { get; set; } // mã lỗi, whitelist phía server
}

public class WebVitalDTO
{
    public string? Name { get; set; }   // LCP | INP | CLS | TTFB | FCP
    public double Value { get; set; }
    public string? Rating { get; set; } // good | needs-improvement | poor
    public string? Route { get; set; }  // "/movie/:id" (FE đã chuẩn hoá, server chuẩn hoá lại)
    public string? Device { get; set; }
}

public class ClientApiTimingDTO
{
    public string? Route { get; set; }  // đường dẫn API đã chuẩn hoá
    public string? Method { get; set; }
    public int Status { get; set; }     // 0 = lỗi mạng
    public double DurationMs { get; set; }
}

/// <summary>Tổng hợp theo giờ (UTC) trả cho trang admin. Trung bình = Total / Samples.</summary>
public class PlayerTelemetryBucketDTO
{
    public DateTime HourUtc { get; set; }
    public long Sessions { get; set; }
    public double WatchSeconds { get; set; }
    public long Errors { get; set; }
    public long Stalls { get; set; }
    public double StartupMsTotal { get; set; }
    public long StartupSamples { get; set; }
    public Dictionary<string, VitalAggDTO> Vitals { get; set; } = new();
}

public class VitalAggDTO
{
    public double Total { get; set; }
    public long Samples { get; set; }
    public long Poor { get; set; }
}

public class PlaybackTelemetryDashboardDTO
{
    public DateTime FromUtc { get; set; }
    public DateTime ToUtcExclusive { get; set; }
    public long DetailOpens { get; set; }
    public long PlaybackStarts { get; set; }
    public long Completed { get; set; }
    public long WatchSeconds { get; set; }
    public double StartRate { get; set; }
    public double CompletionRate { get; set; }
    public List<PlaybackErrorByContentDTO> ErrorsByContent { get; set; } = new();
    public List<PlaybackErrorByDeviceBrowserDTO> ErrorsByDeviceBrowser { get; set; } = new();
}

public class PlaybackErrorByContentDTO
{
    public string ContentType { get; set; } = string.Empty;
    public Guid? ContentId { get; set; }
    public string ErrorCode { get; set; } = string.Empty;
    public long Count { get; set; }
}

public class PlaybackErrorByDeviceBrowserDTO
{
    public string ErrorCode { get; set; } = string.Empty;
    public string Device { get; set; } = "unknown";
    public string Browser { get; set; } = "unknown";
    public long Count { get; set; }
}
