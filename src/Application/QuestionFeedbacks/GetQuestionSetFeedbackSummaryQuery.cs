using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;

namespace CleanArchitectureBase.Application.QuestionFeedbacks;

/// <summary>Số đánh giá "chưa xử lý" của một câu: chỉ tính đánh giá chấm đúng phiên bản hiện tại của câu</summary>
public class QuestionFeedbackSummaryDto
{
    public Guid QuestionId { get; set; }
    public int OpenDown { get; set; }
    public int OpenUp { get; set; }
}

/// <summary>Tổng hợp đánh giá chưa xử lý theo từng câu của một bộ, dành cho chủ bộ / người được sửa</summary>
[Authorize]
public class GetQuestionSetFeedbackSummaryQuery : IRequest<List<QuestionFeedbackSummaryDto>>
{
    public Guid QuestionSetId { get; set; }
}

public class GetQuestionSetFeedbackSummaryQueryValidator : AbstractValidator<GetQuestionSetFeedbackSummaryQuery>
{
    public GetQuestionSetFeedbackSummaryQueryValidator()
    {
        RuleFor(x => x.QuestionSetId).NotEmpty().WithMessage("QuestionSetId không được để trống");
    }
}

public class GetQuestionSetFeedbackSummaryQueryHandler
    : IRequestHandler<GetQuestionSetFeedbackSummaryQuery, List<QuestionFeedbackSummaryDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public GetQuestionSetFeedbackSummaryQueryHandler(IApplicationDbContext context, IUser user,
        IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<List<QuestionFeedbackSummaryDto>> Handle(GetQuestionSetFeedbackSummaryQuery request,
        CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;

        if (!await _questionSetService.CanUserEditQuestionSet(userId, request.QuestionSetId))
        {
            throw new ErrorCodeException(ErrorCodes.QUESTION_FEEDBACK_NOT_ALLOWED,
                "Không có quyền xem tổng hợp đánh giá của bộ câu hỏi này");
        }

        return await _context.QuestionFeedbacks
            .AsNoTracking()
            .Where(f => f.Question!.QuestionSetId == request.QuestionSetId
                && !f.Question.IsDeleted
                && f.QuestionVersion == f.Question.Version)
            .GroupBy(f => f.QuestionId)
            .Select(g => new QuestionFeedbackSummaryDto
            {
                QuestionId = g.Key,
                OpenDown = g.Count(f => !f.IsPositive),
                OpenUp = g.Count(f => f.IsPositive)
            })
            .OrderByDescending(s => s.OpenDown)
            .ThenByDescending(s => s.OpenUp)
            .ThenBy(s => s.QuestionId)
            .ToListAsync(cancellationToken);
    }
}
