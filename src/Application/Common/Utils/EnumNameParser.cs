namespace CleanArchitectureBase.Application.Common.Utils;

public static class EnumNameParser
{
    /// <summary>Chỉ nhận tên enum (không phân biệt hoa thường); từ chối số và danh sách ghép bằng dấu phẩy</summary>
    public static bool TryParseName<TEnum>(string? value, out TEnum result) where TEnum : struct, Enum
    {
        foreach (TEnum candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(candidate.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                result = candidate;
                return true;
            }
        }

        result = default;
        return false;
    }
}
