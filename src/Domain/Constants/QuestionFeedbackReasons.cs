namespace CleanArchitectureBase.Domain.Constants;

/// <summary>Mã lý do của đánh giá 👎 (lưu dạng chữ trong QuestionFeedbacks.Reasons)</summary>
public static class QuestionFeedbackReasons
{
    public const string WrongAnswer = "wrong_answer";
    public const string BadTranslation = "bad_translation";
    public const string Ambiguous = "ambiguous";
    public const string Typo = "typo";
    public const string Other = "other";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        WrongAnswer,
        BadTranslation,
        Ambiguous,
        Typo,
        Other
    };
}
