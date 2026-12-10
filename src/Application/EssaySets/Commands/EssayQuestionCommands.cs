using CleanArchitectureBase.Application.Common.Atributes;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.EssaySets.Media;
using CleanArchitectureBase.Application.QuestionSets;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets.Commands;

[Authorize]
public class CreateEssayQuestionCommand : IRequest<Guid>
{
    public Guid EssaySetId { get; set; }
    /// <summary>Giữ nguyên khoảng trắng (Markdown/văn bản thường có nghĩa)</summary>
    [NoTrimRecursive]
    public string? Content { get; set; }
    public string? Format { get; set; }
}

[Authorize]
public class UpdateEssayQuestionCommand : IRequest<Guid>
{
    public Guid EssaySetId { get; set; }
    public Guid QuestionId { get; set; }
    [NoTrimRecursive]
    public string? Content { get; set; }
    public string? Format { get; set; }
}

[Authorize]
public class DeleteEssayQuestionCommand : IRequest<Guid>
{
    public Guid EssaySetId { get; set; }
    public Guid QuestionId { get; set; }
}

[Authorize]
public class ReorderEssayQuestionsCommand : IRequest<Unit>
{
    public Guid EssaySetId { get; set; }
    public List<Guid> QuestionIds { get; set; } = new();
}

public class CreateEssayQuestionCommandValidator : AbstractValidator<CreateEssayQuestionCommand>
{
    public CreateEssayQuestionCommandValidator()
    {
        RuleFor(x => x.Content).EssayContent();
        RuleFor(x => x.Format).EssayFormat();
    }
}

public class UpdateEssayQuestionCommandValidator : AbstractValidator<UpdateEssayQuestionCommand>
{
    public UpdateEssayQuestionCommandValidator()
    {
        RuleFor(x => x.Content).EssayContent();
        RuleFor(x => x.Format).EssayFormat();
    }
}

/// <summary>Phần dùng chung: tải bộ tự luận mà người dùng được sửa, và câu hỏi tự luận còn hoạt động trong bộ</summary>
public abstract class EssayQuestionHandlerBase
{
    protected readonly IApplicationDbContext Context;
    protected readonly IUser User;
    protected readonly IQuestionSetService QuestionSetService;

    protected EssayQuestionHandlerBase(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
    {
        Context = context;
        User = user;
        QuestionSetService = questionSetService;
    }

    protected async Task<QuestionSet> LoadEditableSetAsync(Guid essaySetId, CancellationToken ct)
    {
        QuestionSet set = await EssaySetAccess.LoadAsync(QuestionSetService, essaySetId, ct);
        if (!await QuestionSetService.CanUserEditQuestionSet(User.UserId!.Value, set.Id))
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "Không có quyền sửa bộ câu hỏi này");
        QuestionSetKindGuard.EnsureEssay(set);
        return set;
    }

    protected async Task<Question> LoadQuestionAsync(Guid setId, Guid questionId, CancellationToken ct)
    {
        Question? question = await Context.Questions
            .FirstOrDefaultAsync(q => q.Id == questionId && q.QuestionSetId == setId && !q.IsDeleted
                                      && q.Type == QuestionType.Essay, ct);
        if (question == null)
            throw new ErrorCodeException(ErrorCodes.ESSAY_QUESTION_NOT_FOUND);
        return question;
    }
}

public class CreateEssayQuestionCommandHandler : EssayQuestionHandlerBase, IRequestHandler<CreateEssayQuestionCommand, Guid>
{
    private readonly IEssayMediaService _mediaService;

    public CreateEssayQuestionCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        IEssayMediaService mediaService) : base(context, user, questionSetService)
    {
        _mediaService = mediaService;
    }

    public async Task<Guid> Handle(CreateEssayQuestionCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = await LoadEditableSetAsync(request.EssaySetId, cancellationToken);
        await _mediaService.EnsureAllowedAsync(request.Content, null, User.UserId!.Value, cancellationToken);

        List<int> orders = await Context.Questions
            .Where(q => q.QuestionSetId == set.Id && !q.IsDeleted)
            .Select(q => q.Order)
            .ToListAsync(cancellationToken);

        Question question = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = set.Id,
            Type = QuestionType.Essay,
            QuestionText = request.Content ?? string.Empty,
            TextFormat = EssayContentRules.ParseFormat(request.Format),
            DataJson = "{}",
            Score = 0,
            Order = orders.Count == 0 ? 0 : orders.Max() + 1
        };
        Context.Questions.Add(question);
        set.QuestionCount = orders.Count + 1;
        await Context.SaveChangesAsync(cancellationToken);
        return question.Id;
    }
}

public class UpdateEssayQuestionCommandHandler : EssayQuestionHandlerBase, IRequestHandler<UpdateEssayQuestionCommand, Guid>
{
    private readonly IEssayMediaService _mediaService;

    public UpdateEssayQuestionCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        IEssayMediaService mediaService) : base(context, user, questionSetService)
    {
        _mediaService = mediaService;
    }

    public async Task<Guid> Handle(UpdateEssayQuestionCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = await LoadEditableSetAsync(request.EssaySetId, cancellationToken);
        Question question = await LoadQuestionAsync(set.Id, request.QuestionId, cancellationToken);
        await _mediaService.EnsureAllowedAsync(request.Content, question.QuestionText, User.UserId!.Value, cancellationToken);

        question.QuestionText = request.Content ?? string.Empty;
        question.TextFormat = EssayContentRules.ParseFormat(request.Format);
        await Context.SaveChangesAsync(cancellationToken);
        return question.Id;
    }
}

public class DeleteEssayQuestionCommandHandler : EssayQuestionHandlerBase, IRequestHandler<DeleteEssayQuestionCommand, Guid>
{
    public DeleteEssayQuestionCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
        : base(context, user, questionSetService)
    {
    }

    public async Task<Guid> Handle(DeleteEssayQuestionCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = await LoadEditableSetAsync(request.EssaySetId, cancellationToken);
        Question question = await LoadQuestionAsync(set.Id, request.QuestionId, cancellationToken);

        question.IsDeleted = true;
        set.QuestionCount = Math.Max(0, set.QuestionCount - 1);
        await Context.SaveChangesAsync(cancellationToken);
        return question.Id;
    }
}

public class ReorderEssayQuestionsCommandHandler : EssayQuestionHandlerBase, IRequestHandler<ReorderEssayQuestionsCommand, Unit>
{
    public ReorderEssayQuestionsCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
        : base(context, user, questionSetService)
    {
    }

    public async Task<Unit> Handle(ReorderEssayQuestionsCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = await LoadEditableSetAsync(request.EssaySetId, cancellationToken);
        List<Question> questions = await Context.Questions
            .Where(q => q.QuestionSetId == set.Id && !q.IsDeleted)
            .ToListAsync(cancellationToken);

        bool sameSet = request.QuestionIds.Count == questions.Count
                       && request.QuestionIds.Distinct().Count() == questions.Count
                       && questions.All(q => request.QuestionIds.Contains(q.Id));
        if (!sameSet)
            throw new ErrorCodeException(ErrorCodes.ESSAY_QUESTION_NOT_FOUND, "Danh sách câu hỏi không khớp với bộ");

        foreach (Question question in questions)
            question.Order = request.QuestionIds.IndexOf(question.Id);
        await Context.SaveChangesAsync(cancellationToken);
        return Unit.Value;
    }
}
