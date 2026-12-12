using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.Plans.Service;
using CleanArchitectureBase.Application.Questions.Dtos;
using CleanArchitectureBase.Application.QuestionSets;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Application.Reviews.Fsrs;
using CleanArchitectureBase.Application.Reviews.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Queries;

public enum ReviewScopeKind
{
    Set,
    Folder,
    Due
}

/// <summary>Khoảng tới lần ôn sau (giây) cho từng mức chấm, hiện trên các nút.</summary>
public class ReviewPreviewDto
{
    public long AgainSeconds { get; set; }
    public long HardSeconds { get; set; }
    public long GoodSeconds { get; set; }
    public long EasySeconds { get; set; }

    public static ReviewPreviewDto From(FsrsScheduler scheduler, FsrsCard card, DateTimeOffset now)
    {
        return new ReviewPreviewDto
        {
            AgainSeconds = Seconds(scheduler.PreviewInterval(card, FsrsRating.Again, now)),
            HardSeconds = Seconds(scheduler.PreviewInterval(card, FsrsRating.Hard, now)),
            GoodSeconds = Seconds(scheduler.PreviewInterval(card, FsrsRating.Good, now)),
            EasySeconds = Seconds(scheduler.PreviewInterval(card, FsrsRating.Easy, now))
        };
    }

    private static long Seconds(TimeSpan span) => (long)Math.Round(span.TotalSeconds);
}

public class ReviewCardDto
{
    public QuestionResponseDto Question { get; set; } = null!;
    public Guid QuestionSetId { get; set; }
    /// <summary>"New" | "Learning" | "Review" | "Relearning"</summary>
    public string State { get; set; } = nameof(ReviewState.New);
    public DateTimeOffset? Due { get; set; }
    public ReviewPreviewDto Preview { get; set; } = null!;
}

public class ReviewSessionDto
{
    public List<ReviewCardDto> Cards { get; set; } = new();
    public int NewRemaining { get; set; }
    public int ReviewRemaining { get; set; }
    public DateTimeOffset DayEndUtc { get; set; }
    public string? Title { get; set; }
}

/// <summary>Lấy tối đa 50 thẻ cho phiên ôn: câu đang học đến hạn, câu ôn đến hạn, rồi câu mới (trộn đều vào giữa câu ôn).</summary>
[Authorize]
public class GetReviewSessionQuery : IRequest<ReviewSessionDto>
{
    /// <summary>Set | Folder | Due</summary>
    public string? Scope { get; set; }
    public Guid? Id { get; set; }
}

public static class FsrsCardMapper
{
    public static FsrsCard FromRow(UserQuestionReview row)
    {
        return new FsrsCard(row.State, row.Step, row.Stability, row.Difficulty, row.Due, row.LastReview);
    }
}

public class GetReviewSessionQueryHandler : IRequestHandler<GetReviewSessionQuery, ReviewSessionDto>
{
    public const int MaxCards = 50;
    public static readonly TimeSpan LearnAhead = TimeSpan.FromMinutes(20);

    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IReviewService _reviewService;
    private readonly IQuestionSetService _questionSetService;
    private readonly IPlanService _planService;
    private readonly IFolderTestService _folderTestService;
    private readonly FsrsScheduler _scheduler;
    private readonly TimeProvider _time;

    public GetReviewSessionQueryHandler(IApplicationDbContext context, IUser user, IReviewService reviewService,
        IQuestionSetService questionSetService, IPlanService planService, IFolderTestService folderTestService,
        FsrsScheduler scheduler, TimeProvider time)
    {
        _context = context;
        _user = user;
        _reviewService = reviewService;
        _questionSetService = questionSetService;
        _planService = planService;
        _folderTestService = folderTestService;
        _scheduler = scheduler;
        _time = time;
    }

    public async Task<ReviewSessionDto> Handle(GetReviewSessionQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        if (!Enum.TryParse(request.Scope, ignoreCase: true, out ReviewScopeKind scope) || !Enum.IsDefined(scope)
            || (scope != ReviewScopeKind.Due && request.Id == null))
        {
            throw new ErrorCodeException(ErrorCodes.REVIEW_INVALID_SCOPE, "Phạm vi ôn tập không hợp lệ");
        }

        IQueryable<Question> scoped = await _reviewService.ReviewableQuestionsAsync(userId, cancellationToken);
        string? title = null;
        // thứ tự lấy câu mới theo bộ (thư mục: bộ thêm vào trước lấy trước)
        Dictionary<Guid, int> setRank = new Dictionary<Guid, int>();

        if (scope == ReviewScopeKind.Set)
        {
            Guid setId = request.Id!.Value;
            QuestionSet set = await _questionSetService.GetActiveQuestionSet(setId, cancellationToken)
                              ?? throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);
            if (!await _questionSetService.CanUserViewQuestionSet(userId, set))
            {
                throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "You are not allowed to view this question set");
            }

            QuestionSetKindGuard.EnsureQuiz(set);
            scoped = scoped.Where(q => q.QuestionSetId == setId);
            title = set.Name;
            setRank[setId] = 0;
        }
        else if (scope == ReviewScopeKind.Folder)
        {
            Guid folderId = request.Id!.Value;
            // Quyền hiệu lực gồm quyền kế thừa từ thư mục cha; null là không có quyền hoặc thư mục đã xoá
            if (await _folderTestService.GetEffectiveShareModeAsync(folderId, cancellationToken) == null)
            {
                throw new ErrorCodeException(ErrorCodes.FOLDER_NOT_FOUND, "Không tìm thấy thư mục");
            }

            string folderName = await _context.Folders
                .Where(f => f.Id == folderId)
                .Select(f => f.Name)
                .FirstAsync(cancellationToken);

            // Bộ của cả cây con, thư mục gần gốc ôn trước
            List<Guid> setIds = (await FolderReviewScope.SetIdsBySubtreeAsync(_context, new[] { folderId }, cancellationToken))[folderId];
            for (int i = 0; i < setIds.Count; i++)
            {
                setRank[setIds[i]] = i;
            }

            scoped = scoped.Where(q => setIds.Contains(q.QuestionSetId!.Value));
            title = folderName;
        }

        if (!await _planService.CanLearn(userId))
        {
            throw new ErrorCodeException(ErrorCodes.PLAN_REQUIRE_PLAN, "You are not allowed to learn");
        }

        DateTimeOffset now = _time.GetUtcNow();
        ReviewDayState day = await _reviewService.GetDayStateAsync(userId, now, cancellationToken);

        IQueryable<UserQuestionReview> dueRows = _context.UserQuestionReviews
            .Where(r => r.UserId == userId && r.Due < day.EndUtc && scoped.Any(q => q.Id == r.QuestionId));

        // Câu đang học: chỉ lấy câu đã tới hạn hoặc tới hạn trong khoảng học trước (như Anki), câu sau đó chờ phiên sau
        DateTimeOffset learnAheadUntil = now.Add(LearnAhead);
        List<UserQuestionReview> learning = await dueRows
            .Where(r => r.State != ReviewState.Review && r.Due <= learnAheadUntil)
            .OrderBy(r => r.Due).ThenBy(r => r.QuestionId)
            .Take(MaxCards)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        int reviewTake = Math.Min(day.ReviewRemaining, MaxCards - learning.Count);
        List<UserQuestionReview> reviews = reviewTake <= 0
            ? new List<UserQuestionReview>()
            : await dueRows
                .Where(r => r.State == ReviewState.Review)
                .OrderBy(r => r.Due).ThenBy(r => r.QuestionId)
                .Take(reviewTake)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

        int newTake = scope == ReviewScopeKind.Due ? 0 : Math.Min(day.NewRemaining, MaxCards - learning.Count - reviews.Count);
        List<Guid> newIds = newTake <= 0
            ? new List<Guid>()
            : await PickNewAsync(scoped, userId, setRank, newTake, cancellationToken);

        List<Guid> allIds = learning.Select(r => r.QuestionId).Concat(reviews.Select(r => r.QuestionId)).Concat(newIds).ToList();
        Dictionary<Guid, Question> questions = await _context.Questions
            .Where(q => allIds.Contains(q.Id))
            .AsNoTracking()
            .ToDictionaryAsync(q => q.Id, cancellationToken);

        // Thẻ từ vựng cần các thẻ khác trong bộ để dựng đáp án nhiễu
        List<Guid> flashcardSetIds = questions.Values
            .Where(q => q.Type == QuestionType.LanguageFlashcard)
            .Select(q => q.QuestionSetId!.Value)
            .Distinct()
            .ToList();
        Dictionary<Guid, List<Question>> pools = flashcardSetIds.Count == 0
            ? new Dictionary<Guid, List<Question>>()
            : (await _context.Questions
                .Where(q => flashcardSetIds.Contains(q.QuestionSetId!.Value) && !q.IsDeleted && q.Type == QuestionType.LanguageFlashcard)
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .GroupBy(q => q.QuestionSetId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        // Thẻ từ vựng đã có lịch nhưng bị sửa thành nháp: bỏ khỏi phiên (chấm sẽ bị từ chối)
        foreach (Guid id in questions.Values.Where(q => !ReviewService.IsPlayable(q.Type, q.DataJson)).Select(q => q.Id).ToList())
        {
            questions.Remove(id);
        }

        List<ReviewCardDto> learningCards = learning.Where(r => questions.ContainsKey(r.QuestionId))
            .Select(r => ToCard(questions[r.QuestionId], r, pools, now)).ToList();
        List<ReviewCardDto> reviewCards = reviews.Where(r => questions.ContainsKey(r.QuestionId))
            .Select(r => ToCard(questions[r.QuestionId], r, pools, now)).ToList();
        List<ReviewCardDto> newCards = newIds.Where(questions.ContainsKey)
            .Select(id => ToCard(questions[id], null, pools, now)).ToList();

        return new ReviewSessionDto
        {
            Cards = learningCards.Concat(Interleave(reviewCards, newCards)).ToList(),
            NewRemaining = day.NewRemaining,
            ReviewRemaining = day.ReviewRemaining,
            DayEndUtc = day.EndUtc,
            Title = title
        };
    }

    /// <summary>Câu mới chơi được, chưa có lịch, theo thứ tự bộ rồi thứ tự câu trong bộ.</summary>
    private async Task<List<Guid>> PickNewAsync(IQueryable<Question> scoped, Guid userId, Dictionary<Guid, int> setRank,
        int take, CancellationToken ct)
    {
        var candidates = await scoped
            .Where(q => !_context.UserQuestionReviews.Any(r => r.UserId == userId && r.QuestionId == q.Id))
            .Select(q => new { q.Id, SetId = q.QuestionSetId!.Value, q.Type, q.DataJson, q.Order, q.Created })
            .ToListAsync(ct);

        return candidates
            .Where(c => ReviewService.IsPlayable(c.Type, c.DataJson))
            .OrderBy(c => setRank.GetValueOrDefault(c.SetId, int.MaxValue))
            .ThenBy(c => c.SetId)
            .ThenBy(c => c.Order).ThenBy(c => c.Created).ThenBy(c => c.Id)
            .Take(take)
            .Select(c => c.Id)
            .ToList();
    }

    /// <summary>Câu mới thứ k (từ 0) đứng sau floor((k+1)·n/(m+1)) câu ôn (n câu ôn, m câu mới).</summary>
    public static List<ReviewCardDto> Interleave(List<ReviewCardDto> reviews, List<ReviewCardDto> news)
    {
        List<ReviewCardDto> result = new List<ReviewCardDto>(reviews.Count + news.Count);
        int reviewIndex = 0;
        for (int k = 0; k < news.Count; k++)
        {
            int reviewsBefore = (k + 1) * reviews.Count / (news.Count + 1);
            while (reviewIndex < reviewsBefore)
            {
                result.Add(reviews[reviewIndex++]);
            }

            result.Add(news[k]);
        }

        while (reviewIndex < reviews.Count)
        {
            result.Add(reviews[reviewIndex++]);
        }

        return result;
    }

    private ReviewCardDto ToCard(Question question, UserQuestionReview? row, Dictionary<Guid, List<Question>> pools, DateTimeOffset now)
    {
        List<Question>? pool = pools.GetValueOrDefault(question.QuestionSetId!.Value);
        FsrsCard card = row == null ? FsrsCard.New(now) : FsrsCardMapper.FromRow(row);
        return new ReviewCardDto
        {
            Question = QuestionResponseDto.Mapper.FromEntity(question, null, shuffle: true, isShowAnswer: true,
                quizView: true, flashcardPool: pool),
            QuestionSetId = question.QuestionSetId.Value,
            State = row == null ? nameof(ReviewState.New) : row.State.ToString(),
            Due = row?.Due,
            Preview = ReviewPreviewDto.From(_scheduler, card, now)
        };
    }
}
