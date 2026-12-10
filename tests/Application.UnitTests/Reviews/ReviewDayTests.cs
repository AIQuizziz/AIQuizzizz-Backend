using CleanArchitectureBase.Application.Reviews;

namespace CleanArchitectureBase.Application.UnitTests.Reviews;

[TestFixture]
public class ReviewDayTests
{
    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0)
    {
        return new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.Zero);
    }

    [Test]
    public void BeforeFourAmLocal_BelongsToPreviousDay()
    {
        // 20:30Z = 03:30 sáng 12/12 giờ VN -> vẫn là "ngày 11/12" (bắt đầu 04:00 11/12 VN = 21:00Z 10/12)
        (DateTimeOffset start, DateTimeOffset end) = ReviewDay.Window(Utc(12, 11, 20, 30), "Asia/Ho_Chi_Minh");

        start.Should().Be(Utc(12, 10, 21));
        end.Should().Be(Utc(12, 11, 21));
    }

    [Test]
    public void AtFourAmLocal_StartsNewDay()
    {
        (DateTimeOffset start, DateTimeOffset end) = ReviewDay.Window(Utc(12, 11, 21), "Asia/Ho_Chi_Minh");

        start.Should().Be(Utc(12, 11, 21));
        end.Should().Be(Utc(12, 12, 21));
    }

    [TestCase("Invalid/Zone")]
    [TestCase(null)]
    [TestCase("")]
    public void UnknownTimeZone_FallsBackToVietnam(string? timeZone)
    {
        ReviewDay.Window(Utc(12, 11, 20, 30), timeZone)
            .Should().Be(ReviewDay.Window(Utc(12, 11, 20, 30), "Asia/Ho_Chi_Minh"));
    }

    [Test]
    public void Utc_DayStartsAtFourUtc()
    {
        (DateTimeOffset start, DateTimeOffset end) = ReviewDay.Window(new DateTimeOffset(2026, 12, 11, 3, 59, 0, TimeSpan.Zero), "UTC");

        start.Should().Be(Utc(12, 10, 4));
        end.Should().Be(Utc(12, 11, 4));
    }
}
