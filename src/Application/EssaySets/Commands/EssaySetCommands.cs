using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.QuestionSets;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets.Commands;

[Authorize]
public class CreateEssaySetCommand : IRequest<Guid>
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public QuestionSetVisibilityMode VisibilityMode { get; set; } = QuestionSetVisibilityMode.Private;
}

[Authorize]
public class UpdateEssaySetCommand : IRequest<Guid>
{
    public Guid EssaySetId { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    /// <summary>Bắt buộc: thiếu trường này không được ngầm thành Public (lộ câu trả lời)</summary>
    public QuestionSetVisibilityMode? VisibilityMode { get; set; }
}

[Authorize]
public class DeleteEssaySetCommand : IRequest<Guid>
{
    public Guid EssaySetId { get; set; }
}

public class CreateEssaySetCommandValidator : AbstractValidator<CreateEssaySetCommand>
{
    public CreateEssaySetCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên bộ câu hỏi không được để trống")
            .MaximumLength(200).WithMessage("Tên bộ câu hỏi không được vượt quá 200 ký tự");
        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("Mô tả không được vượt quá 500 ký tự");
        RuleFor(x => x.VisibilityMode).IsInEnum();
    }
}

public class UpdateEssaySetCommandValidator : AbstractValidator<UpdateEssaySetCommand>
{
    public UpdateEssaySetCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Tên bộ câu hỏi không được để trống")
            .MaximumLength(200).WithMessage("Tên bộ câu hỏi không được vượt quá 200 ký tự");
        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("Mô tả không được vượt quá 500 ký tự");
        RuleFor(x => x.VisibilityMode)
            .NotNull().WithMessage("Chế độ hiển thị không được để trống")
            .IsInEnum();
    }
}

public class CreateEssaySetCommandHandler : IRequestHandler<CreateEssaySetCommand, Guid>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;

    public CreateEssaySetCommandHandler(IApplicationDbContext context, IUser user)
    {
        _context = context;
        _user = user;
    }

    public async Task<Guid> Handle(CreateEssaySetCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = new QuestionSet
        {
            Id = Guid.NewGuid(),
            Name = request.Name!.Trim(),
            Description = request.Description,
            VisibilityMode = request.VisibilityMode,
            Kind = QuestionSetKind.Essay,
            QuestionCount = 0
        };
        _context.QuestionSets.Add(set);
        _context.QuestionSetUsers.Add(new QuestionSetUser
        {
            UserId = _user.UserId!.Value,
            QuestionSetId = set.Id,
            ShareMode = QuestionSetUserShareMode.Owner
        });
        await _context.SaveChangesAsync(cancellationToken);
        return set.Id;
    }
}

public class UpdateEssaySetCommandHandler : IRequestHandler<UpdateEssaySetCommand, Guid>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public UpdateEssaySetCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<Guid> Handle(UpdateEssaySetCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = await EssaySetAccess.LoadAsync(_questionSetService, request.EssaySetId, cancellationToken);
        if (!await _questionSetService.CanUserEditQuestionSet(_user.UserId!.Value, set.Id))
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "Không có quyền sửa bộ câu hỏi này");
        QuestionSetKindGuard.EnsureEssay(set);

        set.Name = request.Name!.Trim();
        set.Description = request.Description;
        set.VisibilityMode = request.VisibilityMode!.Value;
        await _context.SaveChangesAsync(cancellationToken);
        return set.Id;
    }
}

public class DeleteEssaySetCommandHandler : IRequestHandler<DeleteEssaySetCommand, Guid>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public DeleteEssaySetCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<Guid> Handle(DeleteEssaySetCommand request, CancellationToken cancellationToken)
    {
        QuestionSet set = await EssaySetAccess.LoadAsync(_questionSetService, request.EssaySetId, cancellationToken);
        if (!await _questionSetService.CanUserDeleteQuestionSet(_user.UserId!.Value, set.Id))
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "Không có quyền xóa bộ câu hỏi này");
        QuestionSetKindGuard.EnsureEssay(set);

        set.IsDeleted = true;
        await _context.SaveChangesAsync(cancellationToken);
        return set.Id;
    }
}
