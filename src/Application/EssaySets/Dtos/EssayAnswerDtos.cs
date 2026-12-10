using CleanArchitectureBase.Application.Common.Models;

namespace CleanArchitectureBase.Application.EssaySets.Dtos;

/// <summary>Câu trả lời ẩn danh: không có bất kỳ thông tin nào về người viết</summary>
public class EssayAnswerDto
{
    /// <summary>Khoá hiển thị ổn định, không suy ra người viết</summary>
    public string Key { get; set; } = null!;
    /// <summary>Nội dung gốc, còn nguyên tham chiếu media:&lt;guid&gt;</summary>
    public string Content { get; set; } = string.Empty;
    public string Format { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EditedAt { get; set; }
    public bool IsMine { get; set; }
}

public class EssayAnswerPageDto
{
    /// <summary>Bài của người đang xem (ghim đầu), null nếu chưa trả lời hoặc là khách</summary>
    public EssayAnswerDto? Mine { get; set; }
    /// <summary>Bài của người khác, mới nhất trước</summary>
    public PaginatedList<EssayAnswerDto> Others { get; set; } = null!;
    /// <summary>guid ảnh -> presigned URL cho mọi tham chiếu trong Mine và Others</summary>
    public Dictionary<Guid, string> Media { get; set; } = new();
}
