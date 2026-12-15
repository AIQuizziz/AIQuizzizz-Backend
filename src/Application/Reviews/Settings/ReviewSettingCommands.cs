using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Settings;

public class ReviewSettingDto
{
    public int NewCardsPerDay { get; set; }
    public int MaxReviewsPerDay { get; set; }
    public string TimeZone { get; set; } = UserReviewSetting.DefaultTimeZone;
    /// <summary>Số lần quên để một câu thành leech</summary>
    public int LeechThreshold { get; set; } = UserReviewSetting.DefaultLeechThreshold;
    /// <summary>"TagOnly" | "Suspend"</summary>
    public string LeechAction { get; set; } = Domain.Entities.LeechAction.TagOnly.ToString();

    public static ReviewSettingDto From(UserReviewSetting setting) => new()
    {
        NewCardsPerDay = setting.NewCardsPerDay,
        MaxReviewsPerDay = setting.MaxReviewsPerDay,
        TimeZone = setting.TimeZone,
        LeechThreshold = setting.LeechThreshold,
        LeechAction = setting.LeechAction.ToString()
    };
}

[Authorize]
public class GetReviewSettingQuery : IRequest<ReviewSettingDto>
{
}

public class GetReviewSettingQueryHandler : IRequestHandler<GetReviewSettingQuery, ReviewSettingDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;

    public GetReviewSettingQueryHandler(IApplicationDbContext context, IUser user)
    {
        _context = context;
        _user = user;
    }

    public async Task<ReviewSettingDto> Handle(GetReviewSettingQuery request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        UserReviewSetting setting = await _context.UserReviewSettings.AsNoTracking()
                                        .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken)
                                    ?? new UserReviewSetting { UserId = userId };
        return ReviewSettingDto.From(setting);
    }
}

[Authorize]
public class UpdateReviewSettingCommand : IRequest<ReviewSettingDto>
{
    public int NewCardsPerDay { get; set; }
    public int MaxReviewsPerDay { get; set; }
    public string? TimeZone { get; set; }
    /// <summary>1..99; null = giữ giá trị cũ</summary>
    public int? LeechThreshold { get; set; }
    /// <summary>"TagOnly" | "Suspend" (không phân biệt hoa thường); null = giữ giá trị cũ</summary>
    public string? LeechAction { get; set; }
}

public class UpdateReviewSettingCommandValidator : AbstractValidator<UpdateReviewSettingCommand>
{
    public const int MaxPerDay = 9999;
    public const int MaxLeechThreshold = 99;

    public UpdateReviewSettingCommandValidator()
    {
        RuleFor(x => x.NewCardsPerDay).InclusiveBetween(0, MaxPerDay)
            .WithMessage($"Số câu mới mỗi ngày phải từ 0 đến {MaxPerDay}");
        RuleFor(x => x.MaxReviewsPerDay).InclusiveBetween(0, MaxPerDay)
            .WithMessage($"Số lượt ôn tối đa mỗi ngày phải từ 0 đến {MaxPerDay}");
        RuleFor(x => x.TimeZone)
            .Must(tz => Extension.ExtensionValidation.IsTimeZoneId(tz) && ReviewDay.IsKnownTimeZone(tz))
            .WithMessage("Múi giờ không hợp lệ (vd. Asia/Ho_Chi_Minh)");
        RuleFor(x => x.LeechThreshold).InclusiveBetween(1, MaxLeechThreshold).When(x => x.LeechThreshold.HasValue)
            .WithMessage($"Ngưỡng leech phải từ 1 đến {MaxLeechThreshold}");
        RuleFor(x => x.LeechAction).Must(a => TryParseLeechAction(a, out _)).When(x => x.LeechAction != null)
            .WithMessage("Hành động leech không hợp lệ (TagOnly hoặc Suspend)");
    }

    /// <summary>Chỉ nhận tên enum (không phân biệt hoa thường), không nhận số</summary>
    public static bool TryParseLeechAction(string? value, out LeechAction action)
    {
        foreach (LeechAction candidate in Enum.GetValues<LeechAction>())
        {
            if (string.Equals(candidate.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                action = candidate;
                return true;
            }
        }

        action = default;
        return false;
    }
}

public class UpdateReviewSettingCommandHandler : IRequestHandler<UpdateReviewSettingCommand, ReviewSettingDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;

    public UpdateReviewSettingCommandHandler(IApplicationDbContext context, IUser user)
    {
        _context = context;
        _user = user;
    }

    public async Task<ReviewSettingDto> Handle(UpdateReviewSettingCommand request, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId!.Value;
        UserReviewSetting? setting = await _context.UserReviewSettings
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (setting == null)
        {
            setting = new UserReviewSetting { UserId = userId };
            _context.UserReviewSettings.Add(setting);
        }

        setting.NewCardsPerDay = request.NewCardsPerDay;
        setting.MaxReviewsPerDay = request.MaxReviewsPerDay;
        setting.TimeZone = request.TimeZone!;
        if (request.LeechThreshold.HasValue)
        {
            setting.LeechThreshold = request.LeechThreshold.Value;
        }

        if (request.LeechAction != null && UpdateReviewSettingCommandValidator.TryParseLeechAction(request.LeechAction, out LeechAction action))
        {
            setting.LeechAction = action;
        }

        await _context.SaveChangesAsync(cancellationToken);
        return ReviewSettingDto.From(setting);
    }
}
