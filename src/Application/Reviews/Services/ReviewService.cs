using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Questions.Utils;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Services;

/// <summary>Khung ngày ôn hiện tại và phần hạn mức còn lại trong ngày.</summary>
public sealed record ReviewDayState(DateTimeOffset StartUtc, DateTimeOffset EndUtc, int NewRemaining, int ReviewRemaining);

public interface IReviewService
{
    Task<ReviewDayState> GetDayStateAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken ct);

    /// <summary>
    /// Câu được ôn: câu và bộ chưa xoá, bộ trắc nghiệm, người dùng xem được bộ (cùng luật CanUserViewQuestionSet).
    /// Chưa lọc thẻ từ vựng nháp (không dịch được sang SQL): dùng IsPlayable sau khi đọc.
    /// </summary>
    Task<IQueryable<Question>> ReviewableQuestionsAsync(Guid userId, CancellationToken ct);
}

public class ReviewService : IReviewService
{
    private readonly IApplicationDbContext _context;
    private readonly IIdentityService _identityService;

    public ReviewService(IApplicationDbContext context, IIdentityService identityService)
    {
        _context = context;
        _identityService = identityService;
    }

    public static bool IsPlayable(QuestionType type, string? dataJson)
    {
        if (type != QuestionType.LanguageFlashcard)
        {
            return true;
        }

        QTypeLanguageFlashcard? card = FlashcardQuizBuilder.Parse(dataJson);
        return card != null && FlashcardQuizBuilder.AnswerText(card) != null;
    }

    public async Task<ReviewDayState> GetDayStateAsync(Guid userId, DateTimeOffset nowUtc, CancellationToken ct)
    {
        UserReviewSetting setting = await _context.UserReviewSettings.AsNoTracking()
                                        .FirstOrDefaultAsync(s => s.UserId == userId, ct)
                                    ?? new UserReviewSetting { UserId = userId };
        (DateTimeOffset start, DateTimeOffset end) = ReviewDay.Window(nowUtc, setting.TimeZone);

        var done = await _context.ReviewLogs
            .Where(l => l.UserId == userId && l.ReviewedAt >= start && l.ReviewedAt < end
                        && (l.StateBefore == ReviewState.New || l.StateBefore == ReviewState.Review))
            .GroupBy(l => l.StateBefore)
            .Select(g => new { State = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int newDone = done.Where(x => x.State == ReviewState.New).Sum(x => x.Count);
        int reviewsDone = done.Where(x => x.State == ReviewState.Review).Sum(x => x.Count);

        return new ReviewDayState(start, end,
            Math.Max(0, setting.NewCardsPerDay - newDone),
            Math.Max(0, setting.MaxReviewsPerDay - reviewsDone));
    }

    public async Task<IQueryable<Question>> ReviewableQuestionsAsync(Guid userId, CancellationToken ct)
    {
        bool privileged = await _identityService.IsInAnyRoleAsync(userId, Roles.Administrator, Roles.Moderator);

        IQueryable<Question> questions = _context.Questions
            .Where(q => !q.IsDeleted && q.QuestionSet != null && !q.QuestionSet.IsDeleted && q.QuestionSet.Kind == QuestionSetKind.Quiz);

        if (privileged)
        {
            return questions;
        }

        return questions.Where(q =>
            q.QuestionSet!.VisibilityMode == QuestionSetVisibilityMode.Public
            || q.QuestionSet.QuestionSetUsers.Any(u => u.UserId == userId)
            || _context.ClassQuestionSets.Any(cqs => cqs.QuestionSetId == q.QuestionSetId
                                                     && _context.ClassUsers.Any(cu => cu.ClassId == cqs.ClassId && cu.UserId == userId))
            // Có quyền ở thư mục chứa bộ hoặc tổ tiên của nó
            || q.QuestionSet.FolderQuestionSets.Any(f => f.Folder != null && !f.Folder.IsDeleted
                                                         && f.Folder.AncestorLinks.Any(c => !c.Ancestor!.IsDeleted
                                                             && c.Ancestor.FolderUsers.Any(u => u.UserId == userId))));
    }
}
