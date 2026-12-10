namespace CleanArchitectureBase.Application.Command.UnitTests.Fakes;

/// <summary>Đồng hồ cho functional test: mặc định giờ hệ thống, SetUtcNow để cố định "bây giờ" (lịch ôn, ranh giới ngày).</summary>
public class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset? _fixedUtcNow;

    public void SetUtcNow(DateTimeOffset utcNow)
    {
        _fixedUtcNow = utcNow.ToUniversalTime();
    }

    public void Reset()
    {
        _fixedUtcNow = null;
    }

    public override DateTimeOffset GetUtcNow()
    {
        return _fixedUtcNow ?? base.GetUtcNow();
    }
}
