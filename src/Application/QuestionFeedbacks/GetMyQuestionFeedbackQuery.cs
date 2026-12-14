using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;

namespace CleanArchitectureBase.Application.QuestionFeedbacks;

/// <summary>Đánh giá của chính người gọi cho một nhóm câu hỏi (câu chưa chấm không có dòng)</summary>
[Authorize]
public class GetMyQuestionFeedbackQuery : IRequest<List<QuestionFeedbackDto>>
{
    public List<Guid> QuestionIds { get; set; } = new();
}

public class GetMyQuestionFeedbackQueryValidator : AbstractValidator<GetMyQuestionFeedbackQuery>
{
    public const int MaxQuestionIds = 500;

    public GetMyQuestionFeedbackQueryValidator()
    {
        RuleFor(x => x.QuestionIds).NotNull().WithMessage("QuestionIds không được để trống")
            .Must(ids => ids == null || ids.Count <= MaxQuestionIds)
            .WithMessage($"Tối đa {MaxQuestionIds} câu hỏi mỗi lần");
    }
}

public class GetMyQuestionFeedbackQueryHandler : IRequestHandler<GetMyQuestionFeedbackQuery, List<QuestionFeedbackDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;

    public GetMyQuestionFeedbackQueryHandler(IApplicationDbContext context, IUser user)
    {
        _context = context;
        _user = user;
    }

    public async Task<List<QuestionFeedbackDto>> Handle(GetMyQuestionFeedbackQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        List<Guid> questionIds = request.QuestionIds.Distinct().ToList();
        if (questionIds.Count == 0)
        {
            return new List<QuestionFeedbackDto>();
        }

        var rows = await _context.QuestionFeedbacks
            .AsNoTracking()
            .Where(f => f.UserId == userId && questionIds.Contains(f.QuestionId) && f.Question != null)
            .Select(f => new { Feedback = f, CurrentVersion = f.Question!.Version })
            .ToListAsync(cancellationToken);

        return rows.Select(r => QuestionFeedbackDto.From(r.Feedback, r.CurrentVersion)).ToList();
    }
}
