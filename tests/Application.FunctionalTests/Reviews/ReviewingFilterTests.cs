using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.QuestionSets.Dtos;
using CleanArchitectureBase.Application.QuestionSets.Queries;
using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ReviewingFilterTests : BaseTestFixture
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private static async Task<Question> FirstQuestion(QuestionSet set)
    {
        return (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order))).First();
    }

    private static async Task<List<Guid>> ReviewingIds()
    {
        PaginatedList<QuestionSetForListResponseDto> page = await SendAsync(new SearchOwnAndSharedQuestionSetQuery
        {
            FilterBy = "Reviewing", PageSize = 50
        });
        return page.Items.Select(i => i.Id).ToList();
    }

    [Test]
    public async Task Reviewing_ListsPublicSetOfOthersWithMyReviews()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet publicOfOther = await ReviewTestData.CreateSetAsync(other, 2, QuestionSetVisibilityMode.Public);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet mineNotStarted = await ReviewTestData.CreateSetAsync(me, 2);
        await ReviewTestData.AddReviewAsync(me, (await FirstQuestion(publicOfOther)).Id, ReviewState.Review, Now.AddDays(1));

        List<Guid> ids = await ReviewingIds();

        ids.Should().Contain(publicOfOther.Id);
        ids.Should().NotContain(mineNotStarted.Id);
    }

    [Test]
    public async Task Reviewing_HidesSetAfterLostAccess()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet set = await ReviewTestData.CreateSetAsync(other, 2, QuestionSetVisibilityMode.Public);
        Guid me = await RunAsDefaultUserAsync();
        await ReviewTestData.AddReviewAsync(me, (await FirstQuestion(set)).Id, ReviewState.Review, Now.AddDays(1));
        set.VisibilityMode = QuestionSetVisibilityMode.Private;
        await UpdateAsync(set);

        List<Guid> ids = await ReviewingIds();

        ids.Should().NotContain(set.Id);
    }
}
