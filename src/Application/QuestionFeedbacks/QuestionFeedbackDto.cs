using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.QuestionFeedbacks;

/// <summary>Đánh giá của chính người gọi cho một câu hỏi</summary>
public class QuestionFeedbackDto
{
    public Guid QuestionId { get; set; }
    public bool IsPositive { get; set; }
    public List<string> Reasons { get; set; } = new();
    public string? Note { get; set; }
    /// <summary>Version của câu lúc chấm</summary>
    public int QuestionVersion { get; set; }
    /// <summary>Câu đã được sửa sau lần chấm (Version hiện tại khác QuestionVersion): coi như chưa chấm bản mới</summary>
    public bool IsOutdated { get; set; }
    public DateTimeOffset LastModified { get; set; }

    public static QuestionFeedbackDto From(QuestionFeedback feedback, int currentQuestionVersion)
    {
        return new QuestionFeedbackDto
        {
            QuestionId = feedback.QuestionId,
            IsPositive = feedback.IsPositive,
            Reasons = feedback.Reasons.ToList(),
            Note = feedback.Note,
            QuestionVersion = feedback.QuestionVersion,
            IsOutdated = feedback.QuestionVersion != currentQuestionVersion,
            LastModified = feedback.LastModified
        };
    }
}
