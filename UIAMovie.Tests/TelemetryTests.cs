using UIAMovie.Application.Services;

namespace UIAMovie.Tests;

public class TelemetryTests
{
    [Test]
    public void VnToUtc_ConvertsUnspecifiedVietnamTimeWithoutUsingServerTimezone()
    {
        var vnLocal = new DateTime(2026, 11, 29, 15, 30, 0, DateTimeKind.Unspecified);

        var utc = VnTime.VnToUtc(vnLocal);

        Assert.That(utc, Is.EqualTo(new DateTime(2026, 11, 29, 8, 30, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void ToVn_PreservesTheExpectedVietnamOffset()
    {
        var utc = new DateTime(2026, 11, 29, 8, 30, 0, DateTimeKind.Utc);

        var vn = VnTime.ToVn(utc);

        Assert.That(vn, Is.EqualTo(new DateTime(2026, 11, 29, 15, 30, 0, DateTimeKind.Utc)));
    }
}
