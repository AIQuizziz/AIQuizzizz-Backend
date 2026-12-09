using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.EssaySets.Dtos;
using CleanArchitectureBase.Application.EssaySets.Media;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets.Queries;

/// <summary>Tìm bộ tự luận. Scope Public cho cả khách; Mine cần đăng nhập.</summary>
public class SearchEssaySetsQuery : IRequest<PaginatedList<EssaySetListItemDto>>
{
    public string? Keyword { get; set; }
    public EssaySetScope Scope { get; set; } = EssaySetScope.Public;
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public class SearchEssaySetsQueryValidator : AbstractValidator<SearchEssaySetsQuery>
{
    public SearchEssaySetsQueryValidator()
    {
        RuleFor(x => x.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Keyword).MaximumLength(200);
        RuleFor(x => x.Scope).IsInEnum();
    }
}

public class SearchEssaySetsQueryHandler : IRequestHandler<SearchEssaySetsQuery, PaginatedList<EssaySetListItemDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;

    public SearchEssaySetsQueryHandler(IApplicationDbContext context, IUser user)
    {
        _context = context;
        _user = user;
    }

    public async Task<PaginatedList<EssaySetListItemDto>> Handle(SearchEssaySetsQuery request, CancellationToken cancellationToken)
    {
        Guid? userId = _user.UserId;
        IQueryable<QuestionSet> sets = _context.QuestionSets.Where(s => !s.IsDeleted && s.Kind == QuestionSetKind.Essay);

        if (request.Scope == EssaySetScope.Mine)
        {
            if (userId == null)
                throw new ErrorCodeException(ErrorCodes.COMMON_UNAUTHORIZED);
            Guid me = userId.Value;
            sets = sets.Where(s => s.QuestionSetUsers.Any(u => u.UserId == me));
        }
        else
        {
            sets = sets.Where(s => s.VisibilityMode == QuestionSetVisibilityMode.Public);
        }

        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            string keyword = request.Keyword.Trim().ToLower();
            sets = sets.Where(s => s.Name.ToLower().Contains(keyword));
        }

        Guid viewer = userId ?? Guid.Empty;
        IQueryable<EssaySetListItemDto> items = sets
            .OrderByDescending(s => s.Created)
            .Select(s => new EssaySetListItemDto
            {
                Id = s.Id,
                Name = s.Name,
                Description = s.Description,
                VisibilityMode = s.VisibilityMode.ToString(),
                QuestionCount = s.QuestionCount,
                AnsweredCount = s.Questions.Count(q => !q.IsDeleted
                                                       && q.UserQuestionSetHistories.Any(h => h.UserId == viewer)),
                Created = s.Created
            });

        return await PaginatedList<EssaySetListItemDto>.CreateAsync(items, request.PageNumber, request.PageSize);
    }
}

/// <summary>Chi tiết bộ tự luận kèm danh sách câu hỏi (nội dung gốc + bản đồ URL ảnh)</summary>
public class GetEssaySetDetailQuery : IRequest<EssaySetDetailDto>
{
    public Guid EssaySetId { get; set; }
}

public class GetEssaySetDetailQueryHandler : IRequestHandler<GetEssaySetDetailQuery, EssaySetDetailDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;
    private readonly IEssayMediaService _mediaService;

    public GetEssaySetDetailQueryHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        IEssayMediaService mediaService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
        _mediaService = mediaService;
    }

    public async Task<EssaySetDetailDto> Handle(GetEssaySetDetailQuery request, CancellationToken cancellationToken)
    {
        Guid? userId = _user.UserId;
        QuestionSet set = await EssaySetAccess.LoadViewableAsync(_questionSetService, request.EssaySetId, userId, cancellationToken);
        Guid viewer = userId ?? Guid.Empty;

        List<EssayQuestionDto> questions = await _context.Questions
            .Where(q => q.QuestionSetId == set.Id && !q.IsDeleted)
            .OrderBy(q => q.Order)
            .Select(q => new EssayQuestionDto
            {
                Id = q.Id,
                Order = q.Order,
                Content = q.QuestionText ?? string.Empty,
                Format = q.TextFormat.ToString(),
                AnswerCount = q.UserQuestionSetHistories.Count(),
                AnsweredByMe = q.UserQuestionSetHistories.Any(h => h.UserId == viewer),
                Created = q.Created
            })
            .ToListAsync(cancellationToken);

        return new EssaySetDetailDto
        {
            Id = set.Id,
            Name = set.Name,
            Description = set.Description,
            VisibilityMode = set.VisibilityMode.ToString(),
            CanEdit = userId != null && await _questionSetService.CanUserEditQuestionSet(userId.Value, set.Id),
            CanDelete = userId != null && await _questionSetService.CanUserDeleteQuestionSet(userId.Value, set.Id),
            Questions = questions,
            Media = await _mediaService.BuildUrlMapAsync(questions.Select(q => (string?)q.Content), cancellationToken)
        };
    }
}
