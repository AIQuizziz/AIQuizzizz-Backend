using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Fsrs;

/// <summary>
/// FSRS-6, port từng nhánh của Scheduler.review_card trong py-fsrs (open-spaced-repetition, MIT) với tham số mặc định.
/// desired_retention 0.9, learning steps [1m, 10m], relearning steps [10m], khoảng tối đa 36500 ngày.
/// Làm tròn kiểu ToEven để khớp round() của Python.
/// </summary>
public sealed class FsrsScheduler
{
    public const double DesiredRetention = 0.9;
    public const int MaximumInterval = 36500;

    private static readonly double[] W =
    {
        0.212, 1.2931, 2.3065, 8.2956, 6.4133, 0.8334, 3.0194, 0.001, 1.8722, 0.1666, 0.796,
        1.4835, 0.0614, 0.2629, 1.6483, 0.6014, 1.8729, 0.5425, 0.0912, 0.0658, 0.1542
    };

    private const double StabilityMin = 0.001;
    private const double MinDifficulty = 1.0;
    private const double MaxDifficulty = 10.0;

    private static readonly TimeSpan[] LearningSteps = { TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10) };
    private static readonly TimeSpan[] RelearningSteps = { TimeSpan.FromMinutes(10) };

    private static readonly (double Start, double End, double Factor)[] FuzzRanges =
    {
        (2.5, 7.0, 0.15),
        (7.0, 20.0, 0.1),
        (20.0, double.PositiveInfinity, 0.05)
    };

    private static readonly double Decay = -W[20];
    private static readonly double Factor = Math.Pow(0.9, 1 / Decay) - 1;

    private readonly bool _enableFuzzing;
    private readonly Func<double> _random;

    public FsrsScheduler(bool enableFuzzing = true, Func<double>? random = null)
    {
        _enableFuzzing = enableFuzzing;
        _random = random ?? Random.Shared.NextDouble;
    }

    public FsrsCard Review(FsrsCard card, FsrsRating rating, DateTimeOffset now)
    {
        return ReviewCore(card, rating, now, _enableFuzzing);
    }

    /// <summary>Khoảng tới lần ôn sau nếu chấm rating lúc now (không fuzz): hiện trên các nút chấm.</summary>
    public TimeSpan PreviewInterval(FsrsCard card, FsrsRating rating, DateTimeOffset now)
    {
        return ReviewCore(card, rating, now, false).Due - now;
    }

    public double Retrievability(FsrsCard card, DateTimeOffset now)
    {
        if (card.LastReview == null || card.Stability == null)
        {
            return 0;
        }

        int elapsedDays = Math.Max(0, WholeDays(now - card.LastReview.Value));
        return Math.Pow(1 + Factor * elapsedDays / card.Stability.Value, Decay);
    }

    private FsrsCard ReviewCore(FsrsCard card, FsrsRating rating, DateTimeOffset now, bool fuzz)
    {
        ReviewState state = card.State;
        int? step = card.Step;
        double? stability = card.Stability;
        double? difficulty = card.Difficulty;
        int? daysSinceLastReview = card.LastReview.HasValue ? WholeDays(now - card.LastReview.Value) : null;
        TimeSpan nextInterval;

        switch (state)
        {
            case ReviewState.Learning:
            case ReviewState.Relearning:
            {
                TimeSpan[] steps = state == ReviewState.Learning ? LearningSteps : RelearningSteps;
                int currentStep = step ?? 0;

                if (state == ReviewState.Learning && (stability == null || difficulty == null))
                {
                    stability = InitialStability(rating);
                    difficulty = ClampDifficulty(InitialDifficulty(rating));
                }
                else if (daysSinceLastReview is < 1)
                {
                    stability = ShortTermStability(stability!.Value, rating);
                    difficulty = NextDifficulty(difficulty!.Value, rating);
                }
                else
                {
                    stability = NextStability(difficulty!.Value, stability!.Value,
                        Retrievability(card, now), rating);
                    difficulty = NextDifficulty(difficulty.Value, rating);
                }

                if (steps.Length == 0 || (currentStep >= steps.Length && rating != FsrsRating.Again))
                {
                    state = ReviewState.Review;
                    step = null;
                    nextInterval = TimeSpan.FromDays(NextIntervalDays(stability.Value));
                    break;
                }

                switch (rating)
                {
                    case FsrsRating.Again:
                        step = 0;
                        nextInterval = steps[0];
                        break;
                    case FsrsRating.Hard:
                        step = currentStep;
                        if (currentStep == 0 && steps.Length == 1)
                        {
                            nextInterval = steps[0] * 1.5;
                        }
                        else if (currentStep == 0 && steps.Length >= 2)
                        {
                            nextInterval = (steps[0] + steps[1]) / 2.0;
                        }
                        else
                        {
                            nextInterval = steps[currentStep];
                        }

                        break;
                    case FsrsRating.Good:
                        if (currentStep + 1 == steps.Length)
                        {
                            state = ReviewState.Review;
                            step = null;
                            nextInterval = TimeSpan.FromDays(NextIntervalDays(stability.Value));
                        }
                        else
                        {
                            step = currentStep + 1;
                            nextInterval = steps[currentStep + 1];
                        }

                        break;
                    case FsrsRating.Easy:
                        state = ReviewState.Review;
                        step = null;
                        nextInterval = TimeSpan.FromDays(NextIntervalDays(stability.Value));
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(rating), rating, null);
                }

                break;
            }
            case ReviewState.Review:
            {
                stability = daysSinceLastReview is < 1
                    ? ShortTermStability(stability!.Value, rating)
                    : NextStability(difficulty!.Value, stability!.Value, Retrievability(card, now), rating);
                difficulty = NextDifficulty(difficulty!.Value, rating);

                if (rating == FsrsRating.Again)
                {
                    if (RelearningSteps.Length == 0)
                    {
                        nextInterval = TimeSpan.FromDays(NextIntervalDays(stability.Value));
                    }
                    else
                    {
                        state = ReviewState.Relearning;
                        step = 0;
                        nextInterval = RelearningSteps[0];
                    }
                }
                else
                {
                    nextInterval = TimeSpan.FromDays(NextIntervalDays(stability.Value));
                }

                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(card), card.State, "Thẻ không ở trạng thái hợp lệ");
        }

        if (fuzz && state == ReviewState.Review)
        {
            nextInterval = FuzzedInterval(nextInterval);
        }

        return new FsrsCard(state, step, stability, difficulty, now + nextInterval, now);
    }

    /// <summary>Số ngày nguyên của khoảng thời gian, như timedelta.days của Python (làm tròn xuống)</summary>
    private static int WholeDays(TimeSpan span)
    {
        return (int)Math.Floor(span.TotalDays);
    }

    private static double ClampDifficulty(double difficulty)
    {
        return Math.Min(Math.Max(difficulty, MinDifficulty), MaxDifficulty);
    }

    private static double ClampStability(double stability)
    {
        return Math.Max(stability, StabilityMin);
    }

    private static double InitialStability(FsrsRating rating)
    {
        return ClampStability(W[(int)rating - 1]);
    }

    private static double InitialDifficulty(FsrsRating rating)
    {
        return W[4] - Math.Exp(W[5] * ((int)rating - 1)) + 1;
    }

    private static int NextIntervalDays(double stability)
    {
        double interval = stability / Factor * (Math.Pow(DesiredRetention, 1 / Decay) - 1);
        int days = (int)Math.Round(interval, MidpointRounding.ToEven);
        return Math.Min(Math.Max(days, 1), MaximumInterval);
    }

    private static double ShortTermStability(double stability, FsrsRating rating)
    {
        double increase = Math.Exp(W[17] * ((int)rating - 3 + W[18])) * Math.Pow(stability, -W[19]);
        if (rating != FsrsRating.Again)
        {
            increase = Math.Max(increase, 1.0);
        }

        return ClampStability(stability * increase);
    }

    private static double NextDifficulty(double difficulty, FsrsRating rating)
    {
        double target = InitialDifficulty(FsrsRating.Easy);
        double delta = -(W[6] * ((int)rating - 3));
        double damped = difficulty + (10.0 - difficulty) * delta / 9.0;
        return ClampDifficulty(W[7] * target + (1 - W[7]) * damped);
    }

    private static double NextStability(double difficulty, double stability, double retrievability, FsrsRating rating)
    {
        double next = rating == FsrsRating.Again
            ? NextForgetStability(difficulty, stability, retrievability)
            : NextRecallStability(difficulty, stability, retrievability, rating);
        return ClampStability(next);
    }

    private static double NextForgetStability(double difficulty, double stability, double retrievability)
    {
        double longTerm = W[11]
                          * Math.Pow(difficulty, -W[12])
                          * (Math.Pow(stability + 1, W[13]) - 1)
                          * Math.Exp((1 - retrievability) * W[14]);
        double shortTerm = stability / Math.Exp(W[17] * W[18]);
        return Math.Min(longTerm, shortTerm);
    }

    private static double NextRecallStability(double difficulty, double stability, double retrievability, FsrsRating rating)
    {
        double hardPenalty = rating == FsrsRating.Hard ? W[15] : 1;
        double easyBonus = rating == FsrsRating.Easy ? W[16] : 1;
        return stability * (1
                             + Math.Exp(W[8])
                             * (11 - difficulty)
                             * Math.Pow(stability, -W[9])
                             * (Math.Exp((1 - retrievability) * W[10]) - 1)
                             * hardPenalty
                             * easyBonus);
    }

    private TimeSpan FuzzedInterval(TimeSpan interval)
    {
        int intervalDays = interval.Days;
        if (intervalDays < 2.5)
        {
            return interval;
        }

        double delta = 1.0;
        foreach ((double start, double end, double factor) in FuzzRanges)
        {
            delta += factor * Math.Max(Math.Min(intervalDays, end) - start, 0.0);
        }

        int minIvl = (int)Math.Round(intervalDays - delta, MidpointRounding.ToEven);
        int maxIvl = (int)Math.Round(intervalDays + delta, MidpointRounding.ToEven);
        minIvl = Math.Max(2, minIvl);
        maxIvl = Math.Min(maxIvl, MaximumInterval);
        minIvl = Math.Min(minIvl, maxIvl);

        double fuzzed = _random() * (maxIvl - minIvl + 1) + minIvl;
        int fuzzedDays = Math.Min((int)Math.Floor(fuzzed), MaximumInterval);
        return TimeSpan.FromDays(fuzzedDays);
    }
}
