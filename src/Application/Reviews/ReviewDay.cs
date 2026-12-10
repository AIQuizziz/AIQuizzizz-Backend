namespace CleanArchitectureBase.Application.Reviews;

/// <summary>
/// "Một ngày ôn" bắt đầu lúc 4 giờ sáng theo múi giờ người dùng (như Anki): ôn lúc 1 giờ sáng vẫn tính cho hôm trước.
/// </summary>
public static class ReviewDay
{
    public const int DayStartHour = 4;
    public const string DefaultTimeZone = "Asia/Ho_Chi_Minh";

    private static readonly TimeZoneInfo FallbackVietnam =
        TimeZoneInfo.CreateCustomTimeZone("UTC+07", TimeSpan.FromHours(7), "UTC+07", "UTC+07");

    /// <summary>Múi giờ hợp lệ (tìm thấy trên máy chủ)?</summary>
    public static bool IsKnownTimeZone(string? timeZoneId)
    {
        return !string.IsNullOrWhiteSpace(timeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _);
    }

    /// <summary>Múi giờ không tìm thấy → Asia/Ho_Chi_Minh; máy thiếu tzdata → +07:00 cố định.</summary>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? zone))
        {
            return zone;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(DefaultTimeZone, out TimeZoneInfo? vietnam) ? vietnam : FallbackVietnam;
    }

    /// <summary>Khung [bắt đầu, kết thúc) (UTC) của ngày ôn chứa thời điểm nowUtc.</summary>
    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) Window(DateTimeOffset nowUtc, string? timeZoneId)
    {
        TimeZoneInfo zone = ResolveTimeZone(timeZoneId);
        DateTime localNow = TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime;
        DateTime dayDate = localNow.AddHours(-DayStartHour).Date;

        return (LocalToUtc(dayDate.AddHours(DayStartHour), zone), LocalToUtc(dayDate.AddDays(1).AddHours(DayStartHour), zone));
    }

    private static DateTimeOffset LocalToUtc(DateTime local, TimeZoneInfo zone)
    {
        DateTime unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // 4 giờ sáng rơi vào khoảng nhảy giờ mùa hè (hiếm) -> lấy giờ hợp lệ kế tiếp
        while (zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddMinutes(30);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(unspecified, zone), TimeSpan.Zero);
    }
}
