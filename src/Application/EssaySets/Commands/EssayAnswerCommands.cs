using System.Data.Common;
using CleanArchitectureBase.Application.Common.Atributes;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.EssaySets.Media;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets.Commands;

[Authorize]
public class CreateMyEssayAnswerCommand : IRequest<Unit>
{
    public Guid EssaySetId { get; set; }
    public Guid QuestionId { get; set; }
    [NoTrimRecursive]
    public string? Content { get; set; }
    public string? Format { get; set; }
}

[Authorize]
public class UpdateMyEssayAnswerCommand : IRequest<Unit>
{
    public Guid EssaySetId { get; set; }
    public Guid QuestionId { get; set; }
    [NoTrimRecursive]
    public string? Content { get; set; }
    public string? Format { get; set; }
}

[Authorize]
public class DeleteMyEssayAnswerCommand : IRequest<Unit>
{
    public Guid EssaySetId { get; set; }
    public Guid QuestionId { get; set; }
}

public class CreateMyEssayAnswerCommandValidator : AbstractValidator<CreateMyEssayAnswerCommand>
{
    public CreateMyEssayAnswerCommandValidator()
    {
        RuleFor(x => x.Content).EssayContent();
        RuleFor(x => x.Format).EssayFormat();
    }
}

public class UpdateMyEssayAnswerCommandValidator : AbstractValidator<UpdateMyEssayAnswerCommand>
{
    public UpdateMyEssayAnswerCommandValidator()
    {
        RuleFor(x => x.Content).EssayContent();
        RuleFor(x => x.Format).EssayFormat();
    }
}

/// <summary>Tải câu hỏi tự luận còn hoạt động trong một bộ mà người dùng xem được</summary>
public static class EssayQuestionAccess
{
    public static async Task<Question> LoadViewableQuestionAsync(IApplicationDbContext context, IQuestionSetService service,
        Guid essaySetId, Guid questionId, Guid? userId, CancellationToken ct)
    {
        QuestionSet set = await EssaySetAccess.LoadViewableAsync(service, essaySetId, userId, ct);
        Question? question = await context.Questions
            .FirstOrDefaultAsync(q => q.Id == questionId && q.QuestionSetId == set.Id && !q.IsDeleted
                                      && q.Type == QuestionType.Essay, ct);
        if (question == null)
            throw new ErrorCodeException(ErrorCodes.ESSAY_QUESTION_NOT_FOUND);
        return question;
    }
}

public class CreateMyEssayAnswerCommandHandler : IRequestHandler<CreateMyEssayAnswerCommand, Unit>
{
    private const string UniqueViolation = "23505";

    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;
    private readonly IEssayMediaService _mediaService;

    public CreateMyEssayAnswerCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        IEssayMediaService mediaService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
        _mediaService = mediaService;
    }

    public async Task<Unit> Handle(CreateMyEssayAnswerCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        Question question = await EssayQuestionAccess.LoadViewableQuestionAsync(_context, _questionSetService,
            request.EssaySetId, request.QuestionId, userId, cancellationToken);

        bool exists = await _context.UserQuestionSetHistories
            .AnyAsync(h => h.UserId == userId && h.QuestionId == question.Id, cancellationToken);
        if (exists)
            throw new ErrorCodeException(ErrorCodes.ESSAY_ALREADY_ANSWERED, "Bạn đã trả lời câu hỏi này");

        await _mediaService.EnsureAllowedAsync(request.Content, null, userId, cancellationToken);

        _context.UserQuestionSetHistories.Add(new UserQuestionSetHistory
        {
            UserId = userId,
            QuestionId = question.Id,
            IsCorrect = true,
            AnswerText = request.Content ?? string.Empty,
            AnswerFormat = EssayContentRules.ParseFormat(request.Format)
        });

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException { SqlState: UniqueViolation })
        {
            // Hai request gửi cùng lúc: khoá (UserId, QuestionId) giữ lại đúng một bài
            throw new ErrorCodeException(ErrorCodes.ESSAY_ALREADY_ANSWERED, "Bạn đã trả lời câu hỏi này");
        }
        return Unit.Value;
    }
}

public class UpdateMyEssayAnswerCommandHandler : IRequestHandler<UpdateMyEssayAnswerCommand, Unit>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;
    private readonly IEssayMediaService _mediaService;

    public UpdateMyEssayAnswerCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        IEssayMediaService mediaService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
        _mediaService = mediaService;
    }

    public async Task<Unit> Handle(UpdateMyEssayAnswerCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        Question question = await EssayQuestionAccess.LoadViewableQuestionAsync(_context, _questionSetService,
            request.EssaySetId, request.QuestionId, userId, cancellationToken);

        UserQuestionSetHistory? answer = await _context.UserQuestionSetHistories
            .FirstOrDefaultAsync(h => h.UserId == userId && h.QuestionId == question.Id, cancellationToken);
        if (answer == null)
            throw new ErrorCodeException(ErrorCodes.ESSAY_ANSWER_NOT_FOUND);

        await _mediaService.EnsureAllowedAsync(request.Content, answer.AnswerText, userId, cancellationToken);

        answer.AnswerText = request.Content ?? string.Empty;
        answer.AnswerFormat = EssayContentRules.ParseFormat(request.Format);
        answer.AnswerEditedAt = DateTimeOffset.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}

public class DeleteMyEssayAnswerCommandHandler : IRequestHandler<DeleteMyEssayAnswerCommand, Unit>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public DeleteMyEssayAnswerCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<Unit> Handle(DeleteMyEssayAnswerCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        Question question = await EssayQuestionAccess.LoadViewableQuestionAsync(_context, _questionSetService,
            request.EssaySetId, request.QuestionId, userId, cancellationToken);

        UserQuestionSetHistory? answer = await _context.UserQuestionSetHistories
            .FirstOrDefaultAsync(h => h.UserId == userId && h.QuestionId == question.Id, cancellationToken);
        if (answer == null)
            throw new ErrorCodeException(ErrorCodes.ESSAY_ANSWER_NOT_FOUND);

        _context.UserQuestionSetHistories.Remove(answer);
        await _context.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
