using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.Reviews.Services;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Queries;

public class ReviewCountItemDto
{
    public Guid Id { get; set; }
    public int New { get; set; }
    public int Due { get; set; }
}

public class ReviewCountsDto
{
    public List<ReviewCountItemDto> Sets { get; set; } = new();
    public List<ReviewCountItemDto> Folders { get; set; } = new();
}

public class ReviewDueSummaryDto
{
    public int Due { get; set; }
    public int SetCount { get; set; }
}

/// <summary>Số câu mới (đã trừ hạn mức hôm nay) và câu đến hạn của từng bộ / thư mục, tính một lần cho cả trang.</summary>
[Authorize]
public class GetReviewCountsQuery : IRequest<ReviewCountsDto>
{
    public List<Guid> QuestionSetIds { get; set; } = new();
    public List<Guid> FolderIds { get; set; } = new();
}

public class GetReviewCountsQueryValidator : AbstractValidator<GetReviewCountsQuery>
{
    public const int MaxIds = 100;

    public GetReviewCountsQueryValidator()
    {
        RuleFor(x => x.QuestionSetIds).Must(ids => ids == null || ids.Count <= MaxIds)
            .WithMessage($"Tối đa {MaxIds} bộ câu hỏi mỗi lần");
        RuleFor(x => x.FolderIds).Must(ids => ids == null || ids.Count <= MaxIds)
            .WithMessage($"Tối đa {MaxIds} thư mục mỗi lần");
    }
}

/// <summary>Số câu tới hạn ôn hôm nay trên mọi bộ (ô "Ôn tất cả" ở trang chủ).</summary>
[Authorize]
public class GetReviewDueSummaryQuery : IRequest<ReviewDueSummaryDto>
{
}

/// <summary>Số câu đến hạn của một nhóm câu: câu đang học/học lại tính hết, câu ôn tối đa phần lượt ôn còn lại.</summary>
internal sealed record DueTally(int Learning, int Review)
{
    public int Capped(int reviewRemaining) => Learning + Math.Min(Review, reviewRemaining);
}

internal static class ReviewCounting
{
    /// <summary>Đếm câu chưa có lịch, chơi được, theo bộ (thẻ từ vựng nháp lọc trong bộ nhớ).</summary>
    public static async Task<Dictionary<Guid, int>> UnstartedBySetAsync(IApplicationDbContext context,
        IQueryable<Question> scoped, Guid userId, CancellationToken ct)
    {
        IQueryable<Question> unstarted = scoped
            .Where(q => !context.UserQuestionReviews.Any(r => r.UserId == userId && r.QuestionId == q.Id));

        Dictionary<Guid, int> counts = await unstarted
            .Where(q => q.Type != QuestionType.LanguageFlashcard)
            .GroupBy(q => q.QuestionSetId!.Value)
            .Select(g => new { SetId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.SetId, x => x.Count, ct);

        var flashcards = await unstarted
            .Where(q => q.Type == QuestionType.LanguageFlashcard)
            .Select(q => new { SetId = q.QuestionSetId!.Value, q.Type, q.DataJson })
            .ToListAsync(ct);
        foreach (var card in flashcards.Where(c => ReviewService.IsPlayable(c.Type, c.DataJson)))
        {
            counts[card.SetId] = counts.GetValueOrDefault(card.SetId) + 1;
        }

        return counts;
    }

    /// <summary>Đếm câu có lịch đến hạn trước hết ngày ôn, theo bộ.</summary>
    public static async Task<Dictionary<Guid, DueTally>> DueBySetAsync(IApplicationDbContext context,
        IQueryable<Question> scoped, Guid userId, DateTimeOffset dayEndUtc, CancellationToken ct)
    {
        var due = context.UserQuestionReviews
            .Where(r => r.UserId == userId && r.Due < dayEndUtc)
            .Join(scoped, r => r.QuestionId, q => q.Id, (r, q) => new { SetId = q.QuestionSetId!.Value, r.State, q.Type, q.DataJson });

        var rows = await due
            .Where(x => x.Type != QuestionType.LanguageFlashcard)
            .GroupBy(x => new { x.SetId, IsReview = x.State == ReviewState.Review })
            .Select(g => new { g.Key.SetId, g.Key.IsReview, Count = g.Count() })
            .ToListAsync(ct);

        // Thẻ từ vựng đã có lịch nhưng bị sửa thành nháp (xoá hết nghĩa): không đếm, như khi lấy phiên ôn
        var flashcards = await due
            .Where(x => x.Type == QuestionType.LanguageFlashcard)
            .Select(x => new { x.SetId, x.State, x.Type, x.DataJson })
            .ToListAsync(ct);
        rows.AddRange(flashcards
            .Where(x => ReviewService.IsPlayable(x.Type, x.DataJson))
            .GroupBy(x => new { x.SetId, IsReview = x.State == ReviewState.Review })
            .Select(g => new { g.Key.SetId, g.Key.IsReview, Count = g.Count() }));

        return rows.GroupBy(x => x.SetId).ToDictionary(
            g => g.Key,
            g => new DueTally(g.Where(x => !x.IsReview).Sum(x => x.Count), g.Where(x => x.IsReview).Sum(x => x.Count)));
    }
}

/// <summary>Các bộ câu hỏi thuộc phạm vi ôn của một thư mục: mọi bộ trong thư mục và cây con chưa xoá của nó.</summary>
internal static class FolderReviewScope
{
    /// <summary>
    /// Với mỗi thư mục: id các bộ của cả cây con (thư mục chưa xoá), xếp theo (Depth trong closure, ngày thêm vào thư mục,
    /// id bộ), bỏ trùng giữ lần đầu. Một lần truy vấn cho mọi thư mục; thư mục không có bộ nào thì danh sách rỗng.
    /// </summary>
    public static async Task<Dictionary<Guid, List<Guid>>> SetIdsBySubtreeAsync(IApplicationDbContext context,
        IReadOnlyCollection<Guid> folderIds, CancellationToken ct)
    {
        List<Guid> ids = folderIds.Distinct().ToList();
        var rows = await context.FolderClosures
            .Where(c => ids.Contains(c.AncestorId) && !c.Descendant!.IsDeleted)
            .Join(context.FolderQuestionSets, c => c.DescendantId, fqs => fqs.FolderId,
                (c, fqs) => new { c.AncestorId, c.Depth, fqs.Created, fqs.QuestionSetId })
            .ToListAsync(ct);

        ILookup<Guid, (int Depth, DateTimeOffset Created, Guid QuestionSetId)> byFolder =
            rows.ToLookup(x => x.AncestorId, x => (x.Depth, x.Created, x.QuestionSetId));
        Dictionary<Guid, List<Guid>> result = new Dictionary<Guid, List<Guid>>();
        foreach (Guid id in ids)
        {
            result[id] = byFolder[id]
                .OrderBy(x => x.Depth).ThenBy(x => x.Created).ThenBy(x => x.QuestionSetId)
                .Select(x => x.QuestionSetId)
                .Distinct()
                .ToList();
        }

        return result;
    }
}

public class GetReviewCountsQueryHandler : IRequestHandler<GetReviewCountsQuery, ReviewCountsDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IReviewService _reviewService;
    private readonly TimeProvider _time;

    public GetReviewCountsQueryHandler(IApplicationDbContext context, IUser user, IReviewService reviewService, TimeProvider time)
    {
        _context = context;
        _user = user;
        _reviewService = reviewService;
        _time = time;
    }

    public async Task<ReviewCountsDto> Handle(GetReviewCountsQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        List<Guid> setIds = (request.QuestionSetIds ?? new List<Guid>()).Distinct().ToList();
        List<Guid> folderIds = (request.FolderIds ?? new List<Guid>()).Distinct().ToList();

        ReviewDayState day = await _reviewService.GetDayStateAsync(userId, _time.GetUtcNow(), cancellationToken);

        // Chỉ thư mục mình có quyền hiệu lực (trực tiếp hoặc kế thừa từ tổ tiên); mỗi bộ tính một lần trong cây con
        List<Guid> liveFolderIds = folderIds.Count == 0
            ? new List<Guid>()
            : await _context.Folders
                .Where(f => folderIds.Contains(f.Id) && !f.IsDeleted)
                .Select(f => f.Id)
                .ToListAsync(cancellationToken);
        Dictionary<Guid, FolderShareMode> modes = await FolderTree.GetEffectiveShareModesAsync(
            _context, liveFolderIds, userId, cancellationToken);
        List<Guid> memberFolderIds = liveFolderIds.Where(modes.ContainsKey).ToList();
        Dictionary<Guid, List<Guid>> folderSets = memberFolderIds.Count == 0
            ? new Dictionary<Guid, List<Guid>>()
            : await FolderReviewScope.SetIdsBySubtreeAsync(_context, memberFolderIds, cancellationToken);

        List<Guid> allSetIds = setIds.Union(folderSets.Values.SelectMany(x => x)).ToList();
        IQueryable<Question> scoped = (await _reviewService.ReviewableQuestionsAsync(userId, cancellationToken))
            .Where(q => allSetIds.Contains(q.QuestionSetId!.Value));

        Dictionary<Guid, int> unstarted = await ReviewCounting.UnstartedBySetAsync(_context, scoped, userId, cancellationToken);
        Dictionary<Guid, DueTally> due = await ReviewCounting.DueBySetAsync(_context, scoped, userId, day.EndUtc, cancellationToken);

        ReviewCountsDto result = new ReviewCountsDto();
        foreach (Guid setId in setIds)
        {
            DueTally tally = due.GetValueOrDefault(setId) ?? new DueTally(0, 0);
            result.Sets.Add(new ReviewCountItemDto
            {
                Id = setId,
                New = Math.Min(unstarted.GetValueOrDefault(setId), day.NewRemaining),
                Due = tally.Capped(day.ReviewRemaining)
            });
        }

        foreach (Guid folderId in memberFolderIds)
        {
            List<Guid> ids = folderSets[folderId];
            int newTotal = ids.Sum(id => unstarted.GetValueOrDefault(id));
            DueTally total = new DueTally(
                ids.Sum(id => due.GetValueOrDefault(id)?.Learning ?? 0),
                ids.Sum(id => due.GetValueOrDefault(id)?.Review ?? 0));
            result.Folders.Add(new ReviewCountItemDto
            {
                Id = folderId,
                New = Math.Min(newTotal, day.NewRemaining),
                Due = total.Capped(day.ReviewRemaining)
            });
        }

        return result;
    }
}

public class GetReviewDueSummaryQueryHandler : IRequestHandler<GetReviewDueSummaryQuery, ReviewDueSummaryDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IReviewService _reviewService;
    private readonly TimeProvider _time;

    public GetReviewDueSummaryQueryHandler(IApplicationDbContext context, IUser user, IReviewService reviewService, TimeProvider time)
    {
        _context = context;
        _user = user;
        _reviewService = reviewService;
        _time = time;
    }

    public async Task<ReviewDueSummaryDto> Handle(GetReviewDueSummaryQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        ReviewDayState day = await _reviewService.GetDayStateAsync(userId, _time.GetUtcNow(), cancellationToken);
        IQueryable<Question> reviewable = await _reviewService.ReviewableQuestionsAsync(userId, cancellationToken);

        Dictionary<Guid, DueTally> due = await ReviewCounting.DueBySetAsync(_context, reviewable, userId, day.EndUtc, cancellationToken);
        DueTally total = new DueTally(due.Values.Sum(t => t.Learning), due.Values.Sum(t => t.Review));
        int setCount = due.Values.Count(t => t.Learning > 0 || (t.Review > 0 && day.ReviewRemaining > 0));

        return new ReviewDueSummaryDto { Due = total.Capped(day.ReviewRemaining), SetCount = setCount };
    }
}
