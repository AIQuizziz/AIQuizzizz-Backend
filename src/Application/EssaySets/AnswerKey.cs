using System.Security.Cryptography;
using System.Text;

namespace CleanArchitectureBase.Application.EssaySets;

/// <summary>
/// Khoá hiển thị ổn định cho một câu trả lời ẩn danh: HMAC(UserId:QuestionId) với secret ngẫu nhiên sinh một lần
/// mỗi tiến trình. Không suy ngược ra người viết; đổi sau mỗi lần khởi động lại (chỉ dùng làm key phía client).
/// </summary>
public static class AnswerKey
{
    private static readonly byte[] Secret = RandomNumberGenerator.GetBytes(32);

    public static string For(Guid userId, Guid questionId)
    {
        byte[] hash = HMACSHA256.HashData(Secret, Encoding.UTF8.GetBytes($"{userId}:{questionId}"));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }
}
