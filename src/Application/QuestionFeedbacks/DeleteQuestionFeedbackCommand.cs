using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.QuestionFeedbacks;

/// <summary>Bỏ đánh giá của mình cho một câu hỏi (chưa có thì không làm gì)</summary>
[Authorize]
public class DeleteQuestionFeedbackCommand : IRequest
{
    public Guid QuestionId { get; set; }
}

public class DeleteQuestionFeedbackCommandValidator : AbstractValidator<DeleteQuestionFeedbackCommand>
{
    public DeleteQuestionFeedbackCommandValidator()
    {
        RuleFor(x => x.QuestionId).NotEmpty().WithMessage("QuestionId không được để trống");
    }
}

public class DeleteQuestionFeedbackCommandHandler : IRequestHandler<DeleteQuestionFeedbackCommand>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;

    public DeleteQuestionFeedbackCommandHandler(IApplicationDbContext context, IUser user)
    {
        _context = context;
        _user = user;
    }

    public async Task Handle(DeleteQuestionFeedbackCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;

        QuestionFeedback? feedback = await _context.QuestionFeedbacks
            .FirstOrDefaultAsync(f => f.QuestionId == request.QuestionId && f.UserId == userId, cancellationToken);
        if (feedback == null)
        {
            return;
        }

        _context.QuestionFeedbacks.Remove(feedback);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
