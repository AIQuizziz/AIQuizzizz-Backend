using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.EssaySets.Commands;
using CleanArchitectureBase.Application.EssaySets.Dtos;
using CleanArchitectureBase.Application.EssaySets.Media;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets.Queries;

/// <summary>Câu trả lời ẩn danh của một câu tự luận. Khách xem được nếu bộ công khai.</summary>
public class GetEssayAnswersQuery : IRequest<EssayAnswerPageDto>
{
    public Guid EssaySetId { get; set; }
    public Guid QuestionId { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public class GetEssayAnswersQueryValidator : AbstractValidator<GetEssayAnswersQuery>
{
    public GetEssayAnswersQueryValidator()
    {
        RuleFor(x => x.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
    }
}

public class GetEssayAnswersQueryHandler : IRequestHandler<GetEssayAnswersQuery, EssayAnswerPageDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;
    private readonly IEssayMediaService _mediaService;

    public GetEssayAnswersQueryHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        IEssayMediaService mediaService)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
        _mediaService = mediaService;
    }

    public async Task<EssayAnswerPageDto> Handle(GetEssayAnswersQuery request, CancellationToken cancellationToken)
    {
        Guid? userId = _user.UserId;
        Question question = await EssayQuestionAccess.LoadViewableQuestionAsync(_context, _questionSetService,
            request.EssaySetId, request.QuestionId, userId, cancellationToken);

        EssayAnswerDto? mine = null;
        if (userId != null)
        {
            UserQuestionSetHistory? own = await _context.UserQuestionSetHistories.AsNoTracking()
                .FirstOrDefaultAsync(h => h.UserId == userId.Value && h.QuestionId == question.Id, cancellationToken);
            if (own != null)
                mine = ToDto(own, isMine: true);
        }

        Guid viewer = userId ?? Guid.Empty;
        IQueryable<UserQuestionSetHistory> others = _context.UserQuestionSetHistories.AsNoTracking()
            .Where(h => h.QuestionId == question.Id && h.UserId != viewer)
            .OrderByDescending(h => h.Created)
            .ThenBy(h => h.UserId);

        int total = await others.CountAsync(cancellationToken);
        List<UserQuestionSetHistory> rows = await others
            .Skip((request.PageNumber - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);
        List<EssayAnswerDto> items = rows.Select(h => ToDto(h, isMine: false)).ToList();

        IEnumerable<string?> contents = items.Select(a => (string?)a.Content).Append(mine?.Content);
        return new EssayAnswerPageDto
        {
            Mine = mine,
            Others = new PaginatedList<EssayAnswerDto>(items, total, request.PageNumber, request.PageSize),
            Media = await _mediaService.BuildUrlMapAsync(contents, cancellationToken)
        };
    }

    private static EssayAnswerDto ToDto(UserQuestionSetHistory history, bool isMine) => new EssayAnswerDto
    {
        Key = AnswerKey.For(history.UserId, history.QuestionId),
        Content = history.AnswerText ?? string.Empty,
        Format = (history.AnswerFormat ?? TextFormat.PlainText).ToString(),
        CreatedAt = history.Created,
        EditedAt = history.AnswerEditedAt,
        IsMine = isMine
    };
}
