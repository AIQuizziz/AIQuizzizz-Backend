namespace CleanArchitectureBase.Domain.Entities;

/// <summary>
/// Đánh giá chất lượng 👍/👎 của một người cho một câu hỏi (mỗi người một dòng mỗi câu).
/// "Chưa xử lý" = QuestionVersion == Question.Version và câu chưa bị xoá: sửa câu (Version tăng) là xử lý xong.
/// </summary>
public class QuestionFeedback : BaseAuditableEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuestionId { get; set; }
    /// <summary>Người chấm</summary>
    public Guid UserId { get; set; }
    /// <summary>Question.Version lúc lưu (mỗi lần lưu lại cập nhật)</summary>
    public int QuestionVersion { get; set; }
    /// <summary>👍 = true</summary>
    public bool IsPositive { get; set; }
    /// <summary>Mã lý do (QuestionFeedbackReasons), chỉ có khi IsPositive = false, không trùng</summary>
    public List<string> Reasons { get; set; } = new();
    /// <summary>Ghi chú ≤ 1000 ký tự, đã cắt khoảng trắng, rỗng thì null</summary>
    public string? Note { get; set; }

    public Question? Question { get; set; }
}
