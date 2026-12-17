using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.QuestionSets.Queries;

/// <summary>Người đã học một bộ câu hỏi (Học + Ôn tập), chỉ chủ bộ hoặc người có quyền sửa xem được</summary>
[Authorize]
public record GetQuestionSetLearnersQuery : IRequest<QuestionSetLearnersDto>
{
    public Guid QuestionSetId { get; init; }
}

public class QuestionSetLearnersDto
{
    /// <summary>Số câu chưa xoá của bộ</summary>
    public int TotalQuestions { get; set; }
    /// <summary>Sắp theo LastActivity giảm dần</summary>
    public List<QuestionSetLearnerDto> Learners { get; set; } = new();
}

/// <summary>Một người học. Không có email, không có UserId.</summary>
public class QuestionSetLearnerDto
{
    /// <summary>FullName đã cắt phần từ "@" trở đi; rỗng nếu không có tên</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>Là người gọi API</summary>
    public bool IsMe { get; set; }
    /// <summary>Số câu có lịch sử Học trả lời đúng</summary>
    public int LearnCorrect { get; set; }
    /// <summary>Số thẻ Ôn tập đã có lịch</summary>
    public int ReviewStarted { get; set; }
    /// <summary>Số thẻ đến hạn (Due &lt;= bây giờ) mà chính người đó không tạm ngưng và không đang hoãn</summary>
    public int ReviewDue { get; set; }
    /// <summary>Lần gần nhất học (Created/LastModified của lịch sử) hoặc ôn (LastReview)</summary>
    public DateTimeOffset LastActivity { get; set; }
}

public static class QuestionSetLearnerNames
{
    /// <summary>Tên hiển thị không lộ email: bỏ phần từ "@" đầu tiên trở đi, cắt khoảng trắng; null/rỗng thành ""</summary>
    public static string MaskDisplayName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "";
        }

        int at = fullName.IndexOf('@');
        string name = at >= 0 ? fullName.Substring(0, at) : fullName;
        return name.Trim();
    }
}

public class GetQuestionSetLearnersQueryHandler : IRequestHandler<GetQuestionSetLearnersQuery, QuestionSetLearnersDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IQuestionSetService _questionSetService;
    private readonly IUser _user;
    private readonly TimeProvider _time;

    public GetQuestionSetLearnersQueryHandler(
        IApplicationDbContext context,
        IQuestionSetService questionSetService,
        IUser user,
        TimeProvider time)
    {
        _context = context;
        _questionSetService = questionSetService;
        _user = user;
        _time = time;
    }

    public async Task<QuestionSetLearnersDto> Handle(GetQuestionSetLearnersQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;

        QuestionSet? questionSet = await _questionSetService.GetActiveQuestionSet(request.QuestionSetId, cancellationToken);
        if (questionSet == null)
        {
            throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);
        }

        bool canEdit = await _questionSetService.CanUserEditQuestionSet(userId, questionSet.Id);
        if (canEdit == false)
        {
            throw new ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION,
                "You are not allowed to view learners of this question set");
        }

        DateTimeOffset now = _time.GetUtcNow();

        IQueryable<Guid> questionIds = _context.Questions
            .Where(q => q.QuestionSetId == questionSet.Id && q.IsDeleted == false)
            .Select(q => q.Id);

        int totalQuestions = await questionIds.CountAsync(cancellationToken);

        // Gom theo người phía DB: mỗi người một dòng cho lịch sử Học và một dòng cho Ôn tập
        List<HistoryAggregate> histories = await _context.UserQuestionSetHistories
            .Where(h => questionIds.Contains(h.QuestionId))
            .GroupBy(h => h.UserId)
            .Select(g => new HistoryAggregate
            {
                UserId = g.Key,
                LearnCorrect = g.Count(h => h.IsCorrect),
                LastActivity = g.Max(h => h.LastModified > h.Created ? h.LastModified : h.Created)
            })
            .ToListAsync(cancellationToken);

        // Cờ có khoá (UserId, QuestionId) nên left join không nhân dòng review. Thẻ tạm ngưng hoặc đang hoãn
        // (BuriedUntil > now) của chính người đó không tính đến hạn, khớp bộ đếm Ôn tập của họ
        List<ReviewAggregate> reviews = await (
                from r in _context.UserQuestionReviews
                where questionIds.Contains(r.QuestionId)
                join f in _context.UserQuestionFlags
                    on new { r.UserId, r.QuestionId } equals new { f.UserId, f.QuestionId } into flags
                from f in flags.DefaultIfEmpty()
                select new
                {
                    r.UserId,
                    r.LastReview,
                    IsDue = r.Due <= now
                        && (f == null || (f.SuspendedAt == null && (f.BuriedUntil == null || f.BuriedUntil <= now)))
                })
            .GroupBy(x => x.UserId)
            .Select(g => new ReviewAggregate
            {
                UserId = g.Key,
                ReviewStarted = g.Count(),
                ReviewDue = g.Count(x => x.IsDue),
                LastActivity = g.Max(x => x.LastReview)
            })
            .ToListAsync(cancellationToken);

        Dictionary<Guid, HistoryAggregate> historyByUser = histories.ToDictionary(h => h.UserId);
        Dictionary<Guid, ReviewAggregate> reviewByUser = reviews.ToDictionary(r => r.UserId);
        List<Guid> learnerIds = historyByUser.Keys.Union(reviewByUser.Keys).ToList();

        Dictionary<Guid, string?> names = await _context.DomainUsers
            .Where(u => learnerIds.Contains(u.Id) && u.IsDeleted == false)
            .Select(u => new { u.Id, u.FullName })
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        List<QuestionSetLearnerDto> learners = new List<QuestionSetLearnerDto>();
        foreach (Guid learnerId in learnerIds)
        {
            if (!names.TryGetValue(learnerId, out string? fullName))
            {
                continue;
            }

            historyByUser.TryGetValue(learnerId, out HistoryAggregate? history);
            reviewByUser.TryGetValue(learnerId, out ReviewAggregate? review);

            learners.Add(new QuestionSetLearnerDto
            {
                DisplayName = QuestionSetLearnerNames.MaskDisplayName(fullName),
                IsMe = learnerId == userId,
                LearnCorrect = history?.LearnCorrect ?? 0,
                ReviewStarted = review?.ReviewStarted ?? 0,
                ReviewDue = review?.ReviewDue ?? 0,
                LastActivity = Latest(history?.LastActivity, review?.LastActivity)
            });
        }

        return new QuestionSetLearnersDto
        {
            TotalQuestions = totalQuestions,
            Learners = learners
                .OrderByDescending(x => x.LastActivity)
                .ThenBy(x => x.DisplayName, StringComparer.Ordinal)
                .ToList()
        };
    }

    /// <summary>Mốc muộn hơn trong hai mốc; người học luôn có ít nhất một trong hai</summary>
    private static DateTimeOffset Latest(DateTimeOffset? learnedAt, DateTimeOffset? reviewedAt)
    {
        if (learnedAt == null)
        {
            return reviewedAt.GetValueOrDefault();
        }

        if (reviewedAt == null)
        {
            return learnedAt.Value;
        }

        return learnedAt.Value >= reviewedAt.Value ? learnedAt.Value : reviewedAt.Value;
    }

    private class HistoryAggregate
    {
        public Guid UserId { get; init; }
        public int LearnCorrect { get; init; }
        public DateTimeOffset LastActivity { get; init; }
    }

    private class ReviewAggregate
    {
        public Guid UserId { get; init; }
        public int ReviewStarted { get; init; }
        public int ReviewDue { get; init; }
        public DateTimeOffset LastActivity { get; init; }
    }
}
