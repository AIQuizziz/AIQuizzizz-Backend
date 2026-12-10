using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.QuestionSets;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets;

/// <summary>Tải bộ tự luận và kiểm tra quyền dùng chung cho các lệnh của khu tự luận</summary>
public static class EssaySetAccess
{
    /// <summary>Bộ còn hoạt động, không thì QUESTION_SET_NOT_FOUND (chưa kiểm tra loại/quyền)</summary>
    public static async Task<QuestionSet> LoadAsync(IQuestionSetService service, Guid essaySetId, CancellationToken ct)
    {
        QuestionSet? set = await service.GetActiveQuestionSet(essaySetId, ct);
        if (set == null)
            throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);
        return set;
    }

    /// <summary>Bộ tự luận mà người dùng (có thể là khách) xem được</summary>
    public static async Task<QuestionSet> LoadViewableAsync(IQuestionSetService service, Guid essaySetId, Guid? userId,
        CancellationToken ct)
    {
        QuestionSet set = await LoadAsync(service, essaySetId, ct);
        if (!await service.CanUserViewQuestionSet(userId, set))
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "Không có quyền xem bộ câu hỏi này");
        QuestionSetKindGuard.EnsureEssay(set);
        return set;
    }
}
