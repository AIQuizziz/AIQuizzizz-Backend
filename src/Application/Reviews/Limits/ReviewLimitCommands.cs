using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.QuestionSets;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Application.Reviews.Settings;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Limits;

/// <summary>Hạn mức ôn tập của riêng người dùng cho một thư mục hoặc một bộ (đúng một trong hai id). Giá trị null = dùng hạn mức chung.</summary>
public class ReviewLimitDto
{
    public Guid? FolderId { get; set; }
    public Guid? QuestionSetId { get; set; }
    public int? NewCardsPerDay { get; set; }
    public int? MaxReviewsPerDay { get; set; }
}

/// <summary>Kiểm quyền và chọn dòng ReviewLimit theo đích (thư mục hoặc bộ) dùng chung cho GET và PUT.</summary>
internal static class ReviewLimitTarget
{
    public static async Task EnsureAccessAsync(IApplicationDbContext context, IQuestionSetService questionSetService,
        Guid userId, Guid? folderId, Guid? questionSetId, CancellationToken cancellationToken)
    {
        if (folderId != null)
        {
            // Quyền hiệu lực gồm quyền kế thừa từ thư mục cha, mọi mức quyền đều đặt được hạn mức của riêng mình
            List<Guid> live = await context.Folders
                .Where(f => f.Id == folderId.Value && !f.IsDeleted)
                .Select(f => f.Id)
                .ToListAsync(cancellationToken);
            Dictionary<Guid, FolderShareMode> modes = await FolderTree.GetEffectiveShareModesAsync(
                context, live, userId, cancellationToken);
            if (!modes.ContainsKey(folderId.Value))
            {
                throw new ErrorCodeException(ErrorCodes.FOLDER_NOT_FOUND, "Không tìm thấy thư mục");
            }

            return;
        }

        QuestionSet set = await questionSetService.GetActiveQuestionSet(questionSetId!.Value, cancellationToken)
                          ?? throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);
        if (!await questionSetService.CanUserViewQuestionSet(userId, set))
        {
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "You are not allowed to view this question set");
        }

        QuestionSetKindGuard.EnsureQuiz(set);
    }

    public static IQueryable<ReviewLimit> Row(IApplicationDbContext context, Guid userId, Guid? folderId, Guid? questionSetId)
    {
        return folderId != null
            ? context.ReviewLimits.Where(l => l.UserId == userId && l.FolderId == folderId)
            : context.ReviewLimits.Where(l => l.UserId == userId && l.QuestionSetId == questionSetId);
    }

    public static ReviewLimitDto ToDto(Guid? folderId, Guid? questionSetId, ReviewLimit? row) => new()
    {
        FolderId = folderId,
        QuestionSetId = questionSetId,
        NewCardsPerDay = row?.NewCardsPerDay,
        MaxReviewsPerDay = row?.MaxReviewsPerDay
    };
}

[Authorize]
public class GetReviewLimitQuery : IRequest<ReviewLimitDto>
{
    public Guid? FolderId { get; set; }
    public Guid? QuestionSetId { get; set; }
}

public class GetReviewLimitQueryValidator : AbstractValidator<GetReviewLimitQuery>
{
    public GetReviewLimitQueryValidator()
    {
        RuleFor(x => x)
            .Must(x => (x.FolderId != null) != (x.QuestionSetId != null))
            .WithMessage("Phải truyền đúng một trong FolderId và QuestionSetId");
    }
}

public class GetReviewLimitQueryHandler : IRequestHandler<GetReviewLimitQuery, ReviewLimitDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public GetReviewLimitQueryHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<ReviewLimitDto> Handle(GetReviewLimitQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        await ReviewLimitTarget.EnsureAccessAsync(_context, _questionSetService, userId, request.FolderId,
            request.QuestionSetId, cancellationToken);

        ReviewLimit? row = await ReviewLimitTarget.Row(_context, userId, request.FolderId, request.QuestionSetId)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        return ReviewLimitTarget.ToDto(request.FolderId, request.QuestionSetId, row);
    }
}

[Authorize]
public class UpdateReviewLimitCommand : IRequest<ReviewLimitDto>
{
    public Guid? FolderId { get; set; }
    public Guid? QuestionSetId { get; set; }
    public int? NewCardsPerDay { get; set; }
    public int? MaxReviewsPerDay { get; set; }
}

public class UpdateReviewLimitCommandValidator : AbstractValidator<UpdateReviewLimitCommand>
{
    public UpdateReviewLimitCommandValidator()
    {
        RuleFor(x => x)
            .Must(x => (x.FolderId != null) != (x.QuestionSetId != null))
            .WithMessage("Phải truyền đúng một trong FolderId và QuestionSetId");
        RuleFor(x => x.NewCardsPerDay).InclusiveBetween(0, UpdateReviewSettingCommandValidator.MaxPerDay)
            .When(x => x.NewCardsPerDay != null)
            .WithMessage($"Số câu mới mỗi ngày phải từ 0 đến {UpdateReviewSettingCommandValidator.MaxPerDay}");
        RuleFor(x => x.MaxReviewsPerDay).InclusiveBetween(0, UpdateReviewSettingCommandValidator.MaxPerDay)
            .When(x => x.MaxReviewsPerDay != null)
            .WithMessage($"Số lượt ôn tối đa mỗi ngày phải từ 0 đến {UpdateReviewSettingCommandValidator.MaxPerDay}");
    }
}

public class UpdateReviewLimitCommandHandler : IRequestHandler<UpdateReviewLimitCommand, ReviewLimitDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;

    public UpdateReviewLimitCommandHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
    }

    public async Task<ReviewLimitDto> Handle(UpdateReviewLimitCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        await ReviewLimitTarget.EnsureAccessAsync(_context, _questionSetService, userId, request.FolderId,
            request.QuestionSetId, cancellationToken);

        ReviewLimit? row = await ReviewLimitTarget.Row(_context, userId, request.FolderId, request.QuestionSetId)
            .FirstOrDefaultAsync(cancellationToken);

        // Cả hai giá trị null nghĩa là bỏ hạn mức riêng, quay về hạn mức chung
        if (request.NewCardsPerDay == null && request.MaxReviewsPerDay == null)
        {
            if (row != null)
            {
                _context.ReviewLimits.Remove(row);
                await _context.SaveChangesAsync(cancellationToken);
            }

            return ReviewLimitTarget.ToDto(request.FolderId, request.QuestionSetId, null);
        }

        if (row == null)
        {
            row = new ReviewLimit { UserId = userId, FolderId = request.FolderId, QuestionSetId = request.QuestionSetId };
            _context.ReviewLimits.Add(row);
        }

        row.NewCardsPerDay = request.NewCardsPerDay;
        row.MaxReviewsPerDay = request.MaxReviewsPerDay;
        await _context.SaveChangesAsync(cancellationToken);
        return ReviewLimitTarget.ToDto(request.FolderId, request.QuestionSetId, row);
    }
}
