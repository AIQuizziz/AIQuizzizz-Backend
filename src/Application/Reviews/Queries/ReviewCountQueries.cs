using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.Reviews.Limits;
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

/// <summary>Số câu đến hạn của một nhóm câu: câu đang học/học lại (không bị hạn mức) và câu ôn (trừ vào hạn mức lượt ôn).</summary>
internal sealed record DueTally(int Learning, int Review);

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

    /// <summary>
    /// Với mỗi thư mục gốc: mỗi bộ trong cây con → các thư mục từ gốc tới thư mục chứa bộ (gồm cả gốc và thư mục chứa).
    /// Bộ nằm ở nhiều thư mục thì lấy thư mục chứa đầu tiên theo cùng thứ tự với <see cref="SetIdsBySubtreeAsync"/>.
    /// </summary>
    public static async Task<Dictionary<Guid, Dictionary<Guid, List<Guid>>>> SetPathsBySubtreeAsync(
        IApplicationDbContext context, IReadOnlyCollection<Guid> folderIds, CancellationToken ct)
    {
        List<Guid> ids = folderIds.Distinct().ToList();
        Dictionary<Guid, Dictionary<Guid, List<Guid>>> result = ids.ToDictionary(id => id, _ => new Dictionary<Guid, List<Guid>>());
        if (ids.Count == 0)
        {
            return result;
        }

        var rows = await context.FolderClosures
            .Where(c => ids.Contains(c.AncestorId) && !c.Descendant!.IsDeleted)
            .Join(context.FolderQuestionSets, c => c.DescendantId, fqs => fqs.FolderId,
                (c, fqs) => new { c.AncestorId, c.DescendantId, c.Depth, fqs.Created, fqs.QuestionSetId })
            .ToListAsync(ct);

        // thư mục chứa đầu tiên của từng bộ dưới từng gốc
        Dictionary<Guid, Dictionary<Guid, (Guid FolderId, int Depth)>> containers = rows
            .GroupBy(x => x.AncestorId)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(x => x.QuestionSetId).ToDictionary(
                    s => s.Key,
                    s => s.OrderBy(x => x.Depth).ThenBy(x => x.Created).ThenBy(x => x.DescendantId)
                        .Select(x => (x.DescendantId, x.Depth))
                        .First()));

        List<Guid> containerIds = containers.Values.SelectMany(d => d.Values.Select(v => v.FolderId)).Distinct().ToList();
        // tổ tiên của từng thư mục chứa, gần nhất trước (Depth 0 là chính nó)
        ILookup<Guid, (Guid AncestorId, int Depth)> ancestors = (await context.FolderClosures
                .Where(c => containerIds.Contains(c.DescendantId))
                .Select(c => new { c.DescendantId, c.AncestorId, c.Depth })
                .ToListAsync(ct))
            .ToLookup(c => c.DescendantId, c => (c.AncestorId, c.Depth));

        foreach ((Guid rootId, Dictionary<Guid, (Guid FolderId, int Depth)> sets) in containers)
        {
            foreach ((Guid setId, (Guid folderId, int depthFromRoot)) in sets)
            {
                // cây thư mục mỗi nút một cha: tổ tiên cách thư mục chứa không quá depthFromRoot nằm trên đường từ gốc xuống
                result[rootId][setId] = ancestors[folderId]
                    .Where(a => a.Depth <= depthFromRoot)
                    .OrderByDescending(a => a.Depth)
                    .Select(a => a.AncestorId)
                    .ToList();
            }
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
        IQueryable<Question> scoped = (await _reviewService.ActiveReviewQuestionsAsync(userId, cancellationToken))
            .Where(q => allSetIds.Contains(q.QuestionSetId!.Value));

        Dictionary<Guid, int> unstarted = await ReviewCounting.UnstartedBySetAsync(_context, scoped, userId, cancellationToken);
        Dictionary<Guid, DueTally> due = await ReviewCounting.DueBySetAsync(_context, scoped, userId, day.EndUtc, cancellationToken);

        ReviewLimitLoader limits = await ReviewLimitLoader.LoadAsync(_context, userId, day, memberFolderIds, cancellationToken);

        // Cùng cách phân bổ với phiên ôn, trên số đếm thay vì từng thẻ (hạn mức kiểu cây nên thứ tự không đổi tổng)
        ReviewCountsDto result = new ReviewCountsDto();
        foreach (Guid setId in setIds)
        {
            (ReviewQuota newQuota, ReviewQuota reviewQuota) = limits.QuotasFor(null, includeFolderLimits: false);
            ReviewCountItemDto item = new ReviewCountItemDto { Id = setId };
            Tally(item, limits.PathFor(null, setId), setId, newQuota, reviewQuota, unstarted, due);
            result.Sets.Add(item);
        }

        foreach (Guid folderId in memberFolderIds)
        {
            (ReviewQuota newQuota, ReviewQuota reviewQuota) = limits.QuotasFor(folderId, includeFolderLimits: true);
            ReviewCountItemDto item = new ReviewCountItemDto { Id = folderId };
            foreach (Guid setId in folderSets[folderId])
            {
                Tally(item, limits.PathFor(folderId, setId), setId, newQuota, reviewQuota, unstarted, due);
            }

            result.Folders.Add(item);
        }

        return result;
    }

    /// <summary>Cộng số mới và số đến hạn của một bộ vào <paramref name="item"/>; câu đang học không bị hạn mức.</summary>
    private static void Tally(ReviewCountItemDto item, IReadOnlyList<Guid> path, Guid setId, ReviewQuota newQuota,
        ReviewQuota reviewQuota, Dictionary<Guid, int> unstarted, Dictionary<Guid, DueTally> due)
    {
        DueTally tally = due.GetValueOrDefault(setId) ?? new DueTally(0, 0);
        item.New += newQuota.TakeMany(path, unstarted.GetValueOrDefault(setId));
        item.Due += tally.Learning + reviewQuota.TakeMany(path, tally.Review);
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
        IQueryable<Question> reviewable = await _reviewService.ActiveReviewQuestionsAsync(userId, cancellationToken);

        Dictionary<Guid, DueTally> due = await ReviewCounting.DueBySetAsync(_context, reviewable, userId, day.EndUtc, cancellationToken);

        // Như phiên scope=Due: hạn mức lượt ôn của từng bộ và hạn mức chung, không áp hạn mức thư mục
        ReviewLimitLoader limits = await ReviewLimitLoader.LoadAsync(_context, userId, day, Array.Empty<Guid>(), cancellationToken);
        ReviewQuota reviewQuota = limits.QuotasFor(null, includeFolderLimits: false).Review;

        // Bộ còn việc: có câu đang học, hoặc có câu ôn mà hạn mức của bộ và hạn mức chung (trước khi phân bổ) còn chỗ
        int setCount = 0;
        foreach ((Guid setId, DueTally tally) in due)
        {
            if (tally.Learning > 0 || (tally.Review > 0 && reviewQuota.RemainingFor(limits.PathFor(null, setId)) > 0))
            {
                setCount++;
            }
        }

        // phân bổ sau khi đếm bộ: TakeMany trừ hạn mức chung nên lượt ôn của bộ sau chỉ nhận phần còn lại
        int total = 0;
        foreach ((Guid setId, DueTally tally) in due)
        {
            total += tally.Learning + reviewQuota.TakeMany(limits.PathFor(null, setId), tally.Review);
        }

        return new ReviewDueSummaryDto { Due = total, SetCount = setCount };
    }
}
