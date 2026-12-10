using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Reviews.Settings;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ReviewSettingTests : BaseTestFixture
{
    [Test]
    public async Task Get_WithoutRow_ReturnsDefaults()
    {
        await RunAsDefaultUserAsync();

        ReviewSettingDto result = await SendAsync(new GetReviewSettingQuery());

        result.NewCardsPerDay.Should().Be(20);
        result.MaxReviewsPerDay.Should().Be(200);
        result.TimeZone.Should().Be("Asia/Ho_Chi_Minh");
    }

    [Test]
    public async Task Update_ThenGet_ReturnsSaved()
    {
        await RunAsDefaultUserAsync();

        await SendAsync(new UpdateReviewSettingCommand { NewCardsPerDay = 5, MaxReviewsPerDay = 50, TimeZone = "Asia/Tokyo" });
        ReviewSettingDto updated = await SendAsync(new UpdateReviewSettingCommand { NewCardsPerDay = 7, MaxReviewsPerDay = 0, TimeZone = "UTC" });
        ReviewSettingDto result = await SendAsync(new GetReviewSettingQuery());

        updated.NewCardsPerDay.Should().Be(7);
        result.NewCardsPerDay.Should().Be(7);
        result.MaxReviewsPerDay.Should().Be(0);
        result.TimeZone.Should().Be("UTC");
    }

    [TestCase(10000, 200)]
    [TestCase(-1, 200)]
    [TestCase(20, 10000)]
    public async Task Update_RejectsOutOfRange(int newPerDay, int maxReviews)
    {
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => SendAsync(new UpdateReviewSettingCommand
            {
                NewCardsPerDay = newPerDay, MaxReviewsPerDay = maxReviews, TimeZone = "UTC"
            }))
            .Should().ThrowAsync<ErrorCodeException>();
    }

    [TestCase("Invalid/Zone")]
    [TestCase("not a zone")]
    [TestCase("")]
    public async Task Update_RejectsBadTimeZone(string timeZone)
    {
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => SendAsync(new UpdateReviewSettingCommand
            {
                NewCardsPerDay = 20, MaxReviewsPerDay = 200, TimeZone = timeZone
            }))
            .Should().ThrowAsync<ErrorCodeException>();
    }
}
