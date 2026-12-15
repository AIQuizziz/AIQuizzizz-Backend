using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Application.Reviews.Services;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Limits;

/// <summary>
/// Nạp một lần mọi thứ cần để áp hạn mức riêng của người dùng: hạn mức theo bộ/thư mục, lượt đã dùng hôm nay theo bộ
/// và đường đi của từng bộ dưới các thư mục gốc. Sau đó tạo quota mới cho từng gốc (phiên ôn, bộ đếm).
/// </summary>
internal sealed class ReviewLimitLoader
{
    private readonly ReviewDayState _day;
    private readonly Dictionary<Guid, ReviewLimit> _setLimits;
    private readonly Dictionary<Guid, ReviewLimit> _folderLimits;
    private readonly Dictionary<Guid, (int New, int Review)> _usedBySet;
    private readonly Dictionary<Guid, List<Guid>> _limitedFolderSets;
    private readonly Dictionary<Guid, Dictionary<Guid, List<Guid>>> _paths;

    private ReviewLimitLoader(ReviewDayState day, List<ReviewLimit> limits, Dictionary<Guid, (int New, int Review)> usedBySet,
        Dictionary<Guid, List<Guid>> limitedFolderSets, Dictionary<Guid, Dictionary<Guid, List<Guid>>> paths)
    {
        _day = day;
        _setLimits = limits.Where(l => l.QuestionSetId != null).ToDictionary(l => l.QuestionSetId!.Value);
        _folderLimits = limits.Where(l => l.FolderId != null).ToDictionary(l => l.FolderId!.Value);
        _usedBySet = usedBySet;
        _limitedFolderSets = limitedFolderSets;
        _paths = paths;
    }

    public static async Task<ReviewLimitLoader> LoadAsync(IApplicationDbContext context, Guid userId, ReviewDayState day,
        IReadOnlyCollection<Guid> rootFolderIds, CancellationToken ct)
    {
        List<ReviewLimit> limits = await context.ReviewLimits
            .Where(l => l.UserId == userId)
            .AsNoTracking()
            .ToListAsync(ct);
        Dictionary<Guid, Dictionary<Guid, List<Guid>>> paths = new Dictionary<Guid, Dictionary<Guid, List<Guid>>>();
        if (limits.Count == 0)
        {
            // không có hạn mức riêng: chỉ còn hạn mức chung, khỏi nạp gì thêm
            return new ReviewLimitLoader(day, limits, new Dictionary<Guid, (int New, int Review)>(),
                new Dictionary<Guid, List<Guid>>(), paths);
        }

        Dictionary<Guid, (int New, int Review)> usedBySet = (await context.ReviewLogs
                .Where(l => l.UserId == userId && l.ReviewedAt >= day.StartUtc && l.ReviewedAt < day.EndUtc
                            && (l.StateBefore == ReviewState.New || l.StateBefore == ReviewState.Review))
                .Join(context.Questions.Where(q => q.QuestionSetId != null), l => l.QuestionId, q => q.Id,
                    (l, q) => new { SetId = q.QuestionSetId!.Value, l.StateBefore })
                .GroupBy(x => new { x.SetId, x.StateBefore })
                .Select(g => new { g.Key.SetId, g.Key.StateBefore, Count = g.Count() })
                .ToListAsync(ct))
            .GroupBy(x => x.SetId)
            .ToDictionary(
                g => g.Key,
                g => (g.Where(x => x.StateBefore == ReviewState.New).Sum(x => x.Count),
                    g.Where(x => x.StateBefore == ReviewState.Review).Sum(x => x.Count)));

        // Đường đi chỉ cần khi có hạn mức thư mục: hạn mức bộ đã nằm ở cuối đường [.., bộ]
        List<Guid> limitedFolderIds = limits.Where(l => l.FolderId != null).Select(l => l.FolderId!.Value).ToList();
        if (limitedFolderIds.Count > 0 && rootFolderIds.Count > 0)
        {
            paths = await FolderReviewScope.SetPathsBySubtreeAsync(context, rootFolderIds, ct);
        }

        HashSet<Guid> foldersOnPaths = paths.Values.SelectMany(p => p.Values.SelectMany(x => x)).Concat(paths.Keys).ToHashSet();
        List<Guid> neededFolderIds = limitedFolderIds.Where(foldersOnPaths.Contains).ToList();
        Dictionary<Guid, List<Guid>> limitedFolderSets = neededFolderIds.Count == 0
            ? new Dictionary<Guid, List<Guid>>()
            : await FolderReviewScope.SetIdsBySubtreeAsync(context, neededFolderIds, ct);

        return new ReviewLimitLoader(day, limits, usedBySet, limitedFolderSets, paths);
    }

    /// <summary>Đường đi để trừ hạn mức: gốc là thư mục thì các thư mục từ gốc tới thư mục chứa rồi tới bộ, không gốc thì chỉ bộ.</summary>
    public IReadOnlyList<Guid> PathFor(Guid? rootFolderId, Guid setId)
    {
        if (rootFolderId == null)
        {
            return new[] { setId };
        }

        if (_paths.TryGetValue(rootFolderId.Value, out Dictionary<Guid, List<Guid>>? sets)
            && sets.TryGetValue(setId, out List<Guid>? folders))
        {
            return folders.Append(setId).ToList();
        }

        // chưa nạp đường đi (không có hạn mức thư mục): chỉ gốc và bộ là đủ
        return new[] { rootFolderId.Value, setId };
    }

    /// <summary>
    /// Quota mới cho một gốc: hạn mức chung còn lại, mọi bộ có hạn mức và (nếu <paramref name="includeFolderLimits"/>)
    /// các thư mục có hạn mức trong cây con của gốc. Phần còn lại của nút = hạn mức − đã dùng hôm nay.
    /// </summary>
    public (ReviewQuota New, ReviewQuota Review) QuotasFor(Guid? rootFolderId, bool includeFolderLimits)
    {
        Dictionary<Guid, int> newNodes = new Dictionary<Guid, int>();
        Dictionary<Guid, int> reviewNodes = new Dictionary<Guid, int>();

        foreach ((Guid setId, ReviewLimit limit) in _setLimits)
        {
            (int usedNew, int usedReview) = _usedBySet.GetValueOrDefault(setId);
            AddNode(newNodes, setId, limit.NewCardsPerDay, usedNew);
            AddNode(reviewNodes, setId, limit.MaxReviewsPerDay, usedReview);
        }

        if (includeFolderLimits && rootFolderId != null)
        {
            foreach (Guid folderId in FoldersInScope(rootFolderId.Value))
            {
                if (!_folderLimits.TryGetValue(folderId, out ReviewLimit? limit))
                {
                    continue;
                }

                // bộ trùng trong cây con chỉ tính một lần (SetIdsBySubtreeAsync đã bỏ trùng)
                List<Guid> subtreeSets = _limitedFolderSets.GetValueOrDefault(folderId) ?? new List<Guid>();
                int usedNew = subtreeSets.Sum(id => _usedBySet.GetValueOrDefault(id).New);
                int usedReview = subtreeSets.Sum(id => _usedBySet.GetValueOrDefault(id).Review);
                AddNode(newNodes, folderId, limit.NewCardsPerDay, usedNew);
                AddNode(reviewNodes, folderId, limit.MaxReviewsPerDay, usedReview);
            }
        }

        return (new ReviewQuota(_day.NewRemaining, newNodes), new ReviewQuota(_day.ReviewRemaining, reviewNodes));
    }

    private IEnumerable<Guid> FoldersInScope(Guid rootFolderId)
    {
        IEnumerable<Guid> onPaths = _paths.TryGetValue(rootFolderId, out Dictionary<Guid, List<Guid>>? sets)
            ? sets.Values.SelectMany(x => x)
            : Enumerable.Empty<Guid>();
        return onPaths.Append(rootFolderId).Distinct();
    }

    private static void AddNode(Dictionary<Guid, int> nodes, Guid nodeId, int? limit, int used)
    {
        if (limit != null)
        {
            nodes[nodeId] = limit.Value - used;
        }
    }
}
