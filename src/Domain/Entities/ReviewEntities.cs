namespace CleanArchitectureBase.Domain.Entities;

/// <summary>Trạng thái lịch ôn của một câu (FSRS). New chỉ xuất hiện trong ReviewLog: câu chưa có dòng UserQuestionReview là câu mới.</summary>
public enum ReviewState
{
    New = 0,
    Learning = 1,
    Review = 2,
    Relearning = 3
}

/// <summary>Hành động khi một câu thành leech (quên quá nhiều lần).</summary>
public enum LeechAction
{
    TagOnly = 0,
    Suspend = 1
}

/// <summary>Lịch ôn của một người cho một câu hỏi (chỉ có khi câu đã được ôn ít nhất một lần).</summary>
public class UserQuestionReview
{
    public Guid UserId { get; set; }
    public Guid QuestionId { get; set; }
    public ReviewState State { get; set; }
    /// <summary>Bước hiện tại trong learning/relearning steps (null khi ở Review)</summary>
    public int? Step { get; set; }
    public double Stability { get; set; }
    public double Difficulty { get; set; }
    public DateTimeOffset Due { get; set; }
    public DateTimeOffset LastReview { get; set; }
    public int Reps { get; set; }
    /// <summary>Số lần quên (bấm Again khi đang ở Review)</summary>
    public int Lapses { get; set; }

    public Question? Question { get; set; }
}

/// <summary>Cờ của một người cho một câu hỏi: tạm ngưng, hoãn tới một lúc, hoặc đánh dấu leech. Chưa có dòng = không có cờ.</summary>
public class UserQuestionFlag
{
    public Guid UserId { get; set; }
    public Guid QuestionId { get; set; }
    /// <summary>Thời điểm tạm ngưng (null = không tạm ngưng)</summary>
    public DateTimeOffset? SuspendedAt { get; set; }
    /// <summary>Hoãn tới thời điểm này (null hoặc đã qua = không hoãn)</summary>
    public DateTimeOffset? BuriedUntil { get; set; }
    public bool IsLeech { get; set; }

    public Question? Question { get; set; }
}

/// <summary>Mỗi lần chấm một dòng: dùng để đếm hạn mức trong ngày, chống chấm trùng, thống kê/tối ưu FSRS sau này.</summary>
public class ReviewLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid QuestionId { get; set; }
    /// <summary>1 = Again, 2 = Hard, 3 = Good, 4 = Easy</summary>
    public int Rating { get; set; }
    public ReviewState StateBefore { get; set; }
    public DateTimeOffset? DueBefore { get; set; }
    public double StabilityAfter { get; set; }
    public double DifficultyAfter { get; set; }
    public DateTimeOffset DueAfter { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }
    /// <summary>Thời gian từ lúc hiện câu tới lúc chấm (Frontend gửi)</summary>
    public int? DurationMs { get; set; }
    /// <summary>Id do Frontend sinh cho mỗi lượt hiện câu: gửi lại cùng id không bị chấm hai lần</summary>
    public Guid ClientReviewId { get; set; }
}

/// <summary>Cài đặt ôn tập của một người. Chưa có dòng = dùng mặc định.</summary>
public class UserReviewSetting
{
    public const int DefaultNewCardsPerDay = 20;
    public const int DefaultMaxReviewsPerDay = 200;
    public const int DefaultLeechThreshold = 8;
    public const string DefaultTimeZone = "Asia/Ho_Chi_Minh";

    public Guid UserId { get; set; }
    public int NewCardsPerDay { get; set; } = DefaultNewCardsPerDay;
    public int MaxReviewsPerDay { get; set; } = DefaultMaxReviewsPerDay;
    public string TimeZone { get; set; } = DefaultTimeZone;
    /// <summary>Số lần quên (Lapses) để một câu thành leech</summary>
    public int LeechThreshold { get; set; } = DefaultLeechThreshold;
    public LeechAction LeechAction { get; set; } = LeechAction.TagOnly;
}

/// <summary>Hạn mức ôn tập riêng của một người cho một thư mục hoặc một bộ câu hỏi (đúng một trong FolderId/QuestionSetId). Giá trị null = dùng hạn mức chung trong UserReviewSetting.</summary>
public class ReviewLimit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? FolderId { get; set; }
    public Folder? Folder { get; set; }
    public Guid? QuestionSetId { get; set; }
    public QuestionSet? QuestionSet { get; set; }
    public int? NewCardsPerDay { get; set; }
    public int? MaxReviewsPerDay { get; set; }
}
