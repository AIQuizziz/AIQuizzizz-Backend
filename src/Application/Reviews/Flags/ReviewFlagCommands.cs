using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.Common.Utils;
using CleanArchitectureBase.Application.QuestionSets;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Application.Reviews.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Flags;

/// <summary>Cờ đang hiệu lực của một câu với người dùng hiện tại.</summary>
public class ReviewFlagDto
{
    public Guid QuestionId { get; set; }
    public bool Suspended { get; set; }
    /// <summary>Đang hoãn (BuriedUntil chưa tới)</summary>
    public bool Buried { get; set; }
    public bool IsLeech { get; set; }
    /// <summary>Số lần quên (0 nếu câu chưa có lịch ôn)</summary>
    public int Lapses { get; set; }
}

public enum ReviewFlagAction
{
    Suspend,
    Unsuspend,
    Bury,
    Unbury,
    ClearLeech
}

internal static class ReviewFlagMapper
{
    public static async Task<List<ReviewFlagDto>> ToDtosAsync(IApplicationDbContext context, Guid userId,
        IReadOnlyList<UserQuestionFlag> flags, DateTimeOffset now, CancellationToken ct)
    {
        if (flags.Count == 0)
        {
            return new List<ReviewFlagDto>();
        }

        List<Guid> ids = flags.Select(f => f.QuestionId).ToList();
        Dictionary<Guid, int> lapses = await context.UserQuestionReviews
            .Where(r => r.UserId == userId && ids.Contains(r.QuestionId))
            .ToDictionaryAsync(r => r.QuestionId, r => r.Lapses, ct);

        return flags.Select(f => new ReviewFlagDto
        {
            QuestionId = f.QuestionId,
            Suspended = f.SuspendedAt != null,
            Buried = f.BuriedUntil > now,
            IsLeech = f.IsLeech,
            Lapses = lapses.GetValueOrDefault(f.QuestionId)
        }).ToList();
    }
}

/// <summary>Cờ đang hiệu lực của người dùng cho các câu (chưa xoá) của một bộ trắc nghiệm xem được.</summary>
[Authorize]
public class GetReviewFlagsQuery : IRequest<List<ReviewFlagDto>>
{
    public Guid QuestionSetId { get; set; }
}

public class GetReviewFlagsQueryHandler : IRequestHandler<GetReviewFlagsQuery, List<ReviewFlagDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IQuestionSetService _questionSetService;
    private readonly TimeProvider _time;

    public GetReviewFlagsQueryHandler(IApplicationDbContext context, IUser user, IQuestionSetService questionSetService,
        TimeProvider time)
    {
        _context = context;
        _user = user;
        _questionSetService = questionSetService;
        _time = time;
    }

    public async Task<List<ReviewFlagDto>> Handle(GetReviewFlagsQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        QuestionSet set = await _questionSetService.GetActiveQuestionSet(request.QuestionSetId, cancellationToken)
                          ?? throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);
        if (!await _questionSetService.CanUserViewQuestionSet(userId, set))
        {
            throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "You are not allowed to view this question set");
        }

        QuestionSetKindGuard.EnsureQuiz(set);

        DateTimeOffset now = _time.GetUtcNow();
        List<UserQuestionFlag> flags = await _context.UserQuestionFlags
            .Where(f => f.UserId == userId && f.Question!.QuestionSetId == set.Id && !f.Question.IsDeleted
                        && (f.SuspendedAt != null || f.BuriedUntil > now || f.IsLeech))
            .OrderBy(f => f.Question!.Order).ThenBy(f => f.QuestionId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return await ReviewFlagMapper.ToDtosAsync(_context, userId, flags, now, cancellationToken);
    }
}

/// <summary>
/// Đặt / gỡ cờ cho các câu ôn được (Action: Suspend | Unsuspend | Bury | Unbury | ClearLeech). Một câu không ôn được thì cả
/// request bị từ chối. Trả về cờ còn hiệu lực của các câu đó sau thao tác.
/// </summary>
[Authorize]
public class UpdateReviewFlagsCommand : IRequest<List<ReviewFlagDto>>
{
    public List<Guid> QuestionIds { get; set; } = new();
    /// <summary>Suspend | Unsuspend | Bury | Unbury | ClearLeech</summary>
    public string Action { get; set; } = string.Empty;
}

public class UpdateReviewFlagsCommandValidator : AbstractValidator<UpdateReviewFlagsCommand>
{
    public const int MaxIds = 500;

    public UpdateReviewFlagsCommandValidator()
    {
        RuleFor(x => x.QuestionIds).Must(ids => ids != null && ids.Count >= 1 && ids.Count <= MaxIds)
            .WithMessage($"Phải có từ 1 đến {MaxIds} câu hỏi");
        RuleFor(x => x.Action).Must(action => TryParseAction(action, out _))
            .WithMessage("Thao tác không hợp lệ");
    }

    public static bool TryParseAction(string? value, out ReviewFlagAction action)
    {
        return EnumNameParser.TryParseName(value, out action);
    }
}

public class UpdateReviewFlagsCommandHandler : IRequestHandler<UpdateReviewFlagsCommand, List<ReviewFlagDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IReviewService _reviewService;
    private readonly TimeProvider _time;

    public UpdateReviewFlagsCommandHandler(IApplicationDbContext context, IUser user, IReviewService reviewService,
        TimeProvider time)
    {
        _context = context;
        _user = user;
        _reviewService = reviewService;
        _time = time;
    }

    public async Task<List<ReviewFlagDto>> Handle(UpdateReviewFlagsCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        if (!UpdateReviewFlagsCommandValidator.TryParseAction(request.Action, out ReviewFlagAction action))
        {
            throw new ErrorCodeException(ErrorCodes.COMMON_INVALID_MODEL, "Thao tác không hợp lệ");
        }

        List<Guid> ids = request.QuestionIds.Distinct().ToList();

        // Quyền theo bản không lọc cờ: câu đang tạm ngưng/hoãn vẫn gỡ cờ được
        IQueryable<Question> reviewable = await _reviewService.ReviewableQuestionsAsync(userId, cancellationToken);
        int found = await reviewable.CountAsync(q => ids.Contains(q.Id), cancellationToken);
        if (found != ids.Count)
        {
            throw new ErrorCodeException(ErrorCodes.REVIEW_QUESTION_NOT_FOUND, "Không tìm thấy câu hỏi để ôn");
        }

        DateTimeOffset now = _time.GetUtcNow();
        Action<UserQuestionFlag> change;
        switch (action)
        {
            case ReviewFlagAction.Suspend:
                change = f => f.SuspendedAt = now;
                break;
            case ReviewFlagAction.Unsuspend:
                change = f => f.SuspendedAt = null;
                break;
            case ReviewFlagAction.Bury:
                // Hoãn tới đầu ngày ôn kế tiếp (4 giờ sáng theo múi giờ của người dùng)
                ReviewDayState day = await _reviewService.GetDayStateAsync(userId, now, cancellationToken);
                change = f => f.BuriedUntil = day.EndUtc;
                break;
            case ReviewFlagAction.Unbury:
                change = f => f.BuriedUntil = null;
                break;
            case ReviewFlagAction.ClearLeech:
                change = f => f.IsLeech = false;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), action, "Thao tác không hợp lệ");
        }

        List<UserQuestionFlag> kept = await QuestionFlagWriter.ApplyAsync(_context, userId, ids, change, now, cancellationToken);
        Dictionary<Guid, UserQuestionFlag> byId = kept.ToDictionary(f => f.QuestionId);
        List<UserQuestionFlag> ordered = ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        return await ReviewFlagMapper.ToDtosAsync(_context, userId, ordered, now, cancellationToken);
    }
}
