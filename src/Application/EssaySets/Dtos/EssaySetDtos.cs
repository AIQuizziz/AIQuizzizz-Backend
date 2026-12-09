namespace CleanArchitectureBase.Application.EssaySets.Dtos;

public enum EssaySetScope
{
    /// <summary>Bộ tự luận công khai</summary>
    Public,
    /// <summary>Bộ của tôi hoặc được chia sẻ cho tôi</summary>
    Mine
}

public class EssaySetListItemDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public string VisibilityMode { get; set; } = null!;
    public int QuestionCount { get; set; }
    /// <summary>Số câu trong bộ mà người đang xem đã trả lời (khách = 0)</summary>
    public int AnsweredCount { get; set; }
    public DateTimeOffset Created { get; set; }
}

public class EssaySetDetailDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public string VisibilityMode { get; set; } = null!;
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public List<EssayQuestionDto> Questions { get; set; } = new();
    /// <summary>guid ảnh -> presigned URL cho mọi tham chiếu media:&lt;guid&gt; trong nội dung câu hỏi</summary>
    public Dictionary<Guid, string> Media { get; set; } = new();
}

public class EssayQuestionDto
{
    public Guid Id { get; set; }
    public int Order { get; set; }
    /// <summary>Nội dung gốc, còn nguyên tham chiếu media:&lt;guid&gt;</summary>
    public string Content { get; set; } = string.Empty;
    public string Format { get; set; } = null!;
    public int AnswerCount { get; set; }
    public bool AnsweredByMe { get; set; }
    public DateTimeOffset Created { get; set; }
}
