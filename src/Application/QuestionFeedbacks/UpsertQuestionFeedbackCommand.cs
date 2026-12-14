using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.QuestionFeedbacks;

/// <summary>Lưu (thêm hoặc đổi) đánh giá 👍/👎 của mình cho một câu hỏi</summary>
[Authorize]
public class UpsertQuestionFeedbackCommand : IRequest<QuestionFeedbackDto>
{
    public Guid QuestionId { get; set; }
    public bool IsPositive { get; set; }
    /// <summary>Mã lý do (QuestionFeedbackReasons), chỉ khi IsPositive = false. Null = không có lý do</summary>
    public List<string>? Reasons { get; set; }
    public string? Note { get; set; }
}

public class UpsertQuestionFeedbackCommandValidator : AbstractValidator<UpsertQuestionFeedbackCommand>
{
    public const int MaxNoteLength = 1000;

    public UpsertQuestionFeedbackCommandValidator()
    {
        RuleFor(x => x.QuestionId).NotEmpty().WithMessage("QuestionId không được để trống");
        RuleForEach(x => x.Reasons)
            .Must(reason => QuestionFeedbackReasons.All.Contains(reason))
            .WithMessage("Lý do không hợp lệ");
        RuleFor(x => x.Reasons).Empty().When(x => x.IsPositive)
            .WithMessage("Đánh giá tốt không kèm lý do");
        RuleFor(x => x.Note).MaximumLength(MaxNoteLength)
            .WithMessage($"Ghi chú tối đa {MaxNoteLength} ký tự");
    }
}

public class UpsertQuestionFeedbackCommandHandler : IRequestHandler<UpsertQuestionFeedbackCommand, QuestionFeedbackDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public UpsertQuestionFeedbackCommandHandler(IApplicationDbContext context, IUser user,
        IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<QuestionFeedbackDto> Handle(UpsertQuestionFeedbackCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;

        // Bộ đã xoá bị query filter của QuestionSet lọc nên QuestionSet = null
        Question? question = await _context.Questions
            .Include(q => q.QuestionSet)
            .FirstOrDefaultAsync(q => q.Id == request.QuestionId && !q.IsDeleted, cancellationToken);

        if (question?.QuestionSet == null
            || question.QuestionSet.Kind != QuestionSetKind.Quiz
            || !await _questionSetService.CanUserViewQuestionSet(userId, question.QuestionSet))
        {
            throw new ErrorCodeException(ErrorCodes.QUESTION_FEEDBACK_NOT_ALLOWED,
                "Không thể đánh giá câu hỏi này");
        }

        QuestionFeedback? feedback = await _context.QuestionFeedbacks
            .FirstOrDefaultAsync(f => f.QuestionId == question.Id && f.UserId == userId, cancellationToken);
        if (feedback == null)
        {
            feedback = new QuestionFeedback { QuestionId = question.Id, UserId = userId };
            _context.QuestionFeedbacks.Add(feedback);
        }

        feedback.IsPositive = request.IsPositive;
        feedback.Reasons = request.IsPositive || request.Reasons == null
            ? new List<string>()
            : request.Reasons.Distinct().ToList();
        feedback.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        feedback.QuestionVersion = question.Version;

        await _context.SaveChangesAsync(cancellationToken);

        return QuestionFeedbackDto.From(feedback, question.Version);
    }
}
