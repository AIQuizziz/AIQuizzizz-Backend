using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.QuestionSets.Commands;

[Authorize]
public class UpdateQuestionSetHistoryCommand : IRequest<Unit>
{
    public Guid QuestionSetId { get; set; }
    public List<QuestionHistoryUpdate> Questions { get; set; } = new();
}

public class QuestionHistoryUpdate
{
    public Guid QuestionId { get; set; }
    public bool IsCorrect { get; set; }
}

public class UpdateQuestionSetHistoryCommandValidator : AbstractValidator<UpdateQuestionSetHistoryCommand>
{
    public UpdateQuestionSetHistoryCommandValidator()
    {
        RuleFor(x => x.QuestionSetId)
            .NotEmpty().WithMessage("QuestionSetId không được để trống");

        RuleFor(x => x.Questions)
            .NotEmpty().WithMessage("Danh sách câu hỏi không được để trống");
    }
}

public class UpdateQuestionSetHistoryCommandHandler : IRequestHandler<UpdateQuestionSetHistoryCommand, Unit>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public UpdateQuestionSetHistoryCommandHandler(
        IApplicationDbContext context,
        IUser user,
        IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<Unit> Handle(UpdateQuestionSetHistoryCommand request, CancellationToken cancellationToken)
    {
        var userId = _user.UserId!.Value;
        
        var questionSet = await _questionSetService.GetActiveQuestionSet(request.QuestionSetId, cancellationToken);
        if (questionSet == null)
            throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);

        // Kiểm tra quyền truy cập question set
        if (!await _questionSetService.CanUserViewQuestionSet(userId, request.QuestionSetId))
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN);

        // Bộ tự luận không có lịch sử học kiểu trắc nghiệm
        QuestionSetKindGuard.EnsureQuiz(questionSet);

        // Chỉ nhận câu hỏi thuộc chính bộ này (chặn ghi lịch sử vào câu của bộ khác, vd câu tự luận ở bộ Private)
        var requestedIds = request.Questions.Select(q => q.QuestionId).Distinct().ToList();
        var validIds = await _context.Questions
            .Where(q => requestedIds.Contains(q.Id) && q.QuestionSetId == request.QuestionSetId && !q.IsDeleted)
            .Select(q => q.Id)
            .ToListAsync(cancellationToken);

        // Lấy các history hiện có của user cho các câu hỏi này
        var existingHistories = await _context.UserQuestionSetHistories
            .Where(h => h.UserId == userId && validIds.Contains(h.QuestionId))
            .ToDictionaryAsync(h => h.QuestionId, cancellationToken);

        foreach (var question in request.Questions.Where(q => validIds.Contains(q.QuestionId)))
        {
            if (existingHistories.TryGetValue(question.QuestionId, out var history))
            {
                history.IsCorrect = question.IsCorrect;
            }
            else
            {
                // Tạo history mới
                var newHistory = new UserQuestionSetHistory
                {
                    UserId = userId,
                    QuestionId = question.QuestionId,
                    IsCorrect = question.IsCorrect,
                };
                _context.UserQuestionSetHistories.Add(newHistory);
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
