using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.QuestionSets;

/// <summary>
/// Chặn dùng nhầm loại bộ câu hỏi: luồng trắc nghiệm chỉ nhận bộ Quiz, luồng tự luận chỉ nhận bộ Essay.
/// </summary>
public static class QuestionSetKindGuard
{
    /// <summary>Ném lỗi nếu bộ không phải trắc nghiệm.</summary>
    public static void EnsureQuiz(QuestionSet set)
    {
        if (set.Kind != QuestionSetKind.Quiz)
            throw new ErrorCodeException(ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED, "Bộ câu hỏi này không phải bộ trắc nghiệm");
    }

    /// <summary>Ném lỗi nếu bộ không phải tự luận.</summary>
    public static void EnsureEssay(QuestionSet set)
    {
        if (set.Kind != QuestionSetKind.Essay)
            throw new ErrorCodeException(ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED, "Bộ câu hỏi này không phải bộ tự luận");
    }
}
