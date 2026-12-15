using System.Data.Common;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.Plans.Service;
using CleanArchitectureBase.Application.Reviews.Flags;
using CleanArchitectureBase.Application.Reviews.Fsrs;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Application.Reviews.Services;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Commands;

public class ReviewCardStateDto
{
    public Guid QuestionId { get; set; }
    /// <summary>"Learning" | "Review" | "Relearning"</summary>
    public string State { get; set; } = string.Empty;
    public DateTimeOffset Due { get; set; }
    /// <summary>Khoảng cho lần chấm tiếp theo (tính tại Due): dùng khi câu quay lại trong phiên</summary>
    public ReviewPreviewDto Preview { get; set; } = null!;
    /// <summary>Số lần quên (Lapses) khi lần chấm này là một lần báo leech; ngược lại null</summary>
    public int? LeechAlert { get; set; }
    /// <summary>True khi lần chấm này vừa tự tạm ngưng thẻ (leech với hành động Suspend)</summary>
    public bool Suspended { get; set; }
}

/// <summary>Chấm một câu ôn tập. Gửi lại cùng ClientReviewId không chấm lần hai.</summary>
[Authorize]
public class SubmitReviewCommand : IRequest<ReviewCardStateDto>
{
    public Guid QuestionId { get; set; }
    /// <summary>1 = Again, 2 = Hard, 3 = Good, 4 = Easy</summary>
    public int Rating { get; set; }
    public Guid ClientReviewId { get; set; }
    public int? DurationMs { get; set; }
}

public class SubmitReviewCommandValidator : AbstractValidator<SubmitReviewCommand>
{
    public const int MaxDurationMs = 3_600_000;

    public SubmitReviewCommandValidator()
    {
        RuleFor(x => x.QuestionId).NotEmpty().WithMessage("QuestionId không được để trống");
        RuleFor(x => x.Rating).InclusiveBetween(1, 4).WithMessage("Mức chấm phải từ 1 đến 4");
        RuleFor(x => x.ClientReviewId).NotEmpty().WithMessage("ClientReviewId không được để trống");
        RuleFor(x => x.DurationMs).InclusiveBetween(0, MaxDurationMs).When(x => x.DurationMs.HasValue)
            .WithMessage("Thời gian trả lời không hợp lệ");
    }
}

public class SubmitReviewCommandHandler : IRequestHandler<SubmitReviewCommand, ReviewCardStateDto>
{
    private const string UniqueViolation = "23505";

    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IReviewService _reviewService;
    private readonly IPlanService _planService;
    private readonly FsrsScheduler _scheduler;
    private readonly TimeProvider _time;

    public SubmitReviewCommandHandler(IApplicationDbContext context, IUser user, IReviewService reviewService,
        IPlanService planService, FsrsScheduler scheduler, TimeProvider time)
    {
        _context = context;
        _user = user;
        _reviewService = reviewService;
        _planService = planService;
        _scheduler = scheduler;
        _time = time;
    }

    public async Task<ReviewCardStateDto> Handle(SubmitReviewCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        IQueryable<Question> reviewable = await _reviewService.ReviewableQuestionsAsync(userId, cancellationToken);
        var question = await reviewable
            .Where(q => q.Id == request.QuestionId)
            .Select(q => new { q.Id, q.Type, q.DataJson })
            .FirstOrDefaultAsync(cancellationToken);
        if (question == null || !ReviewService.IsPlayable(question.Type, question.DataJson))
        {
            throw new ErrorCodeException(ErrorCodes.REVIEW_QUESTION_NOT_FOUND, "Không tìm thấy câu hỏi để ôn");
        }

        if (!await _planService.CanLearn(userId))
        {
            throw new ErrorCodeException(ErrorCodes.PLAN_REQUIRE_PLAN, "You are not allowed to learn");
        }

        bool alreadyGraded = await _context.ReviewLogs
            .AnyAsync(l => l.UserId == userId && l.ClientReviewId == request.ClientReviewId, cancellationToken);
        if (alreadyGraded)
        {
            return await CurrentStateAsync(userId, request.QuestionId, cancellationToken);
        }

        DateTimeOffset now = _time.GetUtcNow();
        FsrsRating rating = (FsrsRating)request.Rating;
        UserQuestionReview? row = await _context.UserQuestionReviews
            .FirstOrDefaultAsync(r => r.UserId == userId && r.QuestionId == request.QuestionId, cancellationToken);
        FsrsCard before = row == null ? FsrsCard.New(now) : FsrsCardMapper.FromRow(row);
        FsrsCard after = _scheduler.Review(before, rating, now);
        bool lapsed = false;

        if (row == null)
        {
            row = new UserQuestionReview { UserId = userId, QuestionId = request.QuestionId };
            _context.UserQuestionReviews.Add(row);
        }
        else if (row.State == ReviewState.Review && rating == FsrsRating.Again)
        {
            row.Lapses++;
            lapsed = true;
        }

        ReviewState stateBefore = row.Reps == 0 ? ReviewState.New : row.State;
        DateTimeOffset? dueBefore = row.Reps == 0 ? null : row.Due;
        row.State = after.State;
        row.Step = after.Step;
        row.Stability = after.Stability!.Value;
        row.Difficulty = after.Difficulty!.Value;
        row.Due = after.Due;
        row.LastReview = now;
        row.Reps++;

        _context.ReviewLogs.Add(new ReviewLog
        {
            UserId = userId,
            QuestionId = request.QuestionId,
            Rating = request.Rating,
            StateBefore = stateBefore,
            DueBefore = dueBefore,
            StabilityAfter = row.Stability,
            DifficultyAfter = row.Difficulty,
            DueAfter = row.Due,
            ReviewedAt = now,
            DurationMs = request.DurationMs,
            ClientReviewId = request.ClientReviewId
        });

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException { SqlState: UniqueViolation })
        {
            // Gửi lại cùng lúc (cùng ClientReviewId) hoặc hai lần chấm đầu tiên song song: giữ lần đã lưu
            return await CurrentStateAsync(userId, request.QuestionId, cancellationToken);
        }

        ReviewCardStateDto result = ToDto(row);
        if (lapsed)
        {
            await ApplyLeechAsync(userId, row, now, result, cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// Chạy SAU khi lượt chấm đã lưu: cờ nằm ở bảng riêng, nên đụng độ trùng khoá với PUT Flags không bị hiểu nhầm là chấm trùng.
    /// </summary>
    private async Task ApplyLeechAsync(Guid userId, UserQuestionReview row, DateTimeOffset now, ReviewCardStateDto result,
        CancellationToken ct)
    {
        UserReviewSetting setting = await _context.UserReviewSettings.AsNoTracking()
                                        .FirstOrDefaultAsync(s => s.UserId == userId, ct)
                                    ?? new UserReviewSetting { UserId = userId };
        if (!LeechRule.IsAlert(row.Lapses, setting.LeechThreshold))
        {
            return;
        }

        bool suspend = setting.LeechAction == LeechAction.Suspend;
        await QuestionFlagWriter.ApplyAsync(_context, userId, new[] { row.QuestionId }, flag =>
        {
            flag.IsLeech = true;
            if (suspend)
            {
                flag.SuspendedAt ??= now;
            }
        }, now, ct);
        result.LeechAlert = row.Lapses;
        result.Suspended = suspend;
    }

    private async Task<ReviewCardStateDto> CurrentStateAsync(Guid userId, Guid questionId, CancellationToken ct)
    {
        UserQuestionReview row = await _context.UserQuestionReviews.AsNoTracking()
                                     .FirstOrDefaultAsync(r => r.UserId == userId && r.QuestionId == questionId, ct)
                                 ?? throw new ErrorCodeException(ErrorCodes.REVIEW_QUESTION_NOT_FOUND, "Không tìm thấy lịch ôn");
        return ToDto(row);
    }

    private ReviewCardStateDto ToDto(UserQuestionReview row)
    {
        return new ReviewCardStateDto
        {
            QuestionId = row.QuestionId,
            State = row.State.ToString(),
            Due = row.Due,
            Preview = ReviewPreviewDto.From(_scheduler, FsrsCardMapper.FromRow(row), row.Due)
        };
    }
}
