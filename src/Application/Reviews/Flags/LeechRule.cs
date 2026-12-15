namespace CleanArchitectureBase.Application.Reviews.Flags;

/// <summary>Quy tắc báo leech: thẻ quên đủ ngưỡng thì báo, rồi báo lại mỗi nửa ngưỡng (làm tròn xuống, tối thiểu 1) lần quên</summary>
public static class LeechRule
{
    /// <summary>
    /// <paramref name="lapses"/> là số lần quên sau khi cộng lần vừa rồi. Với ngưỡng 8 thì báo ở lần 8, 12, 16...
    /// </summary>
    public static bool IsAlert(int lapses, int threshold)
    {
        int step = Math.Max(1, threshold / 2);
        return lapses >= threshold && (lapses - threshold) % step == 0;
    }
}
