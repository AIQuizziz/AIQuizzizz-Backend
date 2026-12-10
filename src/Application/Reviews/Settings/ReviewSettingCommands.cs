using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Reviews.Settings;

public class ReviewSettingDto
{
    public int NewCardsPerDay { get; set; }
    public int MaxReviewsPerDay { get; set; }
    public string TimeZone { get; set; } = UserReviewSetting.DefaultTimeZone;

    public static ReviewSettingDto From(UserReviewSetting setting) => new()
    {
        NewCardsPerDay = setting.NewCardsPerDay,
        MaxReviewsPerDay = setting.MaxReviewsPerDay,
        TimeZone = setting.TimeZone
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
}

public class UpdateReviewSettingCommandValidator : AbstractValidator<UpdateReviewSettingCommand>
{
    public const int MaxPerDay = 9999;

    public UpdateReviewSettingCommandValidator()
    {
        RuleFor(x => x.NewCardsPerDay).InclusiveBetween(0, MaxPerDay)
            .WithMessage($"Số câu mới mỗi ngày phải từ 0 đến {MaxPerDay}");
        RuleFor(x => x.MaxReviewsPerDay).InclusiveBetween(0, MaxPerDay)
            .WithMessage($"Số lượt ôn tối đa mỗi ngày phải từ 0 đến {MaxPerDay}");
        RuleFor(x => x.TimeZone)
            .Must(tz => Extension.ExtensionValidation.IsTimeZoneId(tz) && ReviewDay.IsKnownTimeZone(tz))
            .WithMessage("Múi giờ không hợp lệ (vd. Asia/Ho_Chi_Minh)");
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
        await _context.SaveChangesAsync(cancellationToken);
        return ReviewSettingDto.From(setting);
    }
}
