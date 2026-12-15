using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.Reviews.Limits;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ReviewLimitTests : BaseTestFixture
{
    private static async Task ShouldFailWith(Func<Task> action, string code)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(code);
    }

    [Test]
    public async Task Put_ThenGet_ReturnsLimit()
    {
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Thư mục" });

        ReviewLimitDto unset = await SendAsync(new GetReviewLimitQuery { QuestionSetId = set.Id });
        ReviewLimitDto putSet = await SendAsync(new UpdateReviewLimitCommand
        {
            QuestionSetId = set.Id, NewCardsPerDay = 5, MaxReviewsPerDay = 0
        });
        await SendAsync(new UpdateReviewLimitCommand { FolderId = folderId, NewCardsPerDay = 3 });
        await SendAsync(new UpdateReviewLimitCommand { QuestionSetId = set.Id, NewCardsPerDay = 6, MaxReviewsPerDay = 40 });

        ReviewLimitDto gotSet = await SendAsync(new GetReviewLimitQuery { QuestionSetId = set.Id });
        ReviewLimitDto gotFolder = await SendAsync(new GetReviewLimitQuery { FolderId = folderId });

        unset.NewCardsPerDay.Should().BeNull();
        unset.MaxReviewsPerDay.Should().BeNull();
        putSet.QuestionSetId.Should().Be(set.Id);
        putSet.NewCardsPerDay.Should().Be(5);
        putSet.MaxReviewsPerDay.Should().Be(0);
        gotSet.NewCardsPerDay.Should().Be(6);
        gotSet.MaxReviewsPerDay.Should().Be(40);
        gotFolder.FolderId.Should().Be(folderId);
        gotFolder.NewCardsPerDay.Should().Be(3);
        gotFolder.MaxReviewsPerDay.Should().BeNull();
        (await CountAsync<ReviewLimit>()).Should().Be(2);
    }

    [Test]
    public async Task Put_BothNull_DeletesRow()
    {
        await RunAsUserWithPlanAsync();
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Thư mục" });
        await SendAsync(new UpdateReviewLimitCommand { FolderId = folderId, NewCardsPerDay = 5, MaxReviewsPerDay = 50 });
        (await CountAsync<ReviewLimit>()).Should().Be(1);

        ReviewLimitDto result = await SendAsync(new UpdateReviewLimitCommand { FolderId = folderId });
        // xoá khi chưa có dòng cũng không lỗi
        await SendAsync(new UpdateReviewLimitCommand { FolderId = folderId });

        result.NewCardsPerDay.Should().BeNull();
        result.MaxReviewsPerDay.Should().BeNull();
        (await CountAsync<ReviewLimit>()).Should().Be(0);
    }

    [Test]
    public async Task Put_OnSharedFolder_IsPerUser()
    {
        Guid memberId = await RunAsUserWithPlanAsync(email: "member-limit@local");
        await RunAsUserWithPlanAsync(email: "owner-limit@local");
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Chia sẻ" });
        await SendAsync(new UpdateReviewLimitCommand { FolderId = folderId, NewCardsPerDay = 5 });
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = folderId,
            SharingModels = new List<UpsertSharingModelDto> { new() { SharingUserId = memberId, ShareMode = "ViewOnly" } }
        });

        await RunAsUserAsync("member-limit@local", "Sa@1234", []);
        ReviewLimitDto before = await SendAsync(new GetReviewLimitQuery { FolderId = folderId });
        await SendAsync(new UpdateReviewLimitCommand { FolderId = folderId, NewCardsPerDay = 7 });
        ReviewLimitDto after = await SendAsync(new GetReviewLimitQuery { FolderId = folderId });

        await RunAsUserAsync("owner-limit@local", "Sa@1234", []);
        ReviewLimitDto owner = await SendAsync(new GetReviewLimitQuery { FolderId = folderId });

        before.NewCardsPerDay.Should().BeNull();
        after.NewCardsPerDay.Should().Be(7);
        owner.NewCardsPerDay.Should().Be(5);
    }

    [Test]
    public async Task Put_FolderWithoutAccess_Fails()
    {
        Guid other = await RunAsDefaultUserAsync(1);
        Folder folder = new Folder { Id = Guid.NewGuid(), Name = "Của người khác" };
        await AddFolderWithClosureAsync(folder);
        await AddAsync(new FolderUser { UserId = other, FolderId = folder.Id, ShareMode = FolderShareMode.Owner });
        await RunAsUserWithPlanAsync();

        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand { FolderId = folder.Id, NewCardsPerDay = 5 }),
            ErrorCodes.FOLDER_NOT_FOUND);
        await ShouldFailWith(() => SendAsync(new GetReviewLimitQuery { FolderId = folder.Id }), ErrorCodes.FOLDER_NOT_FOUND);
        (await CountAsync<ReviewLimit>()).Should().Be(0);
    }

    [Test]
    public async Task Put_SetWithoutAccess_Fails()
    {
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet set = await ReviewTestData.CreateSetAsync(other, 1);
        await RunAsUserWithPlanAsync();

        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand { QuestionSetId = set.Id, NewCardsPerDay = 5 }),
            ErrorCodes.COMMON_FORBIDDEN);
        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand { QuestionSetId = Guid.NewGuid(), NewCardsPerDay = 5 }),
            ErrorCodes.QUESTION_SET_NOT_FOUND);
    }

    [Test]
    public async Task Put_EssaySet_Fails()
    {
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet essay = await ReviewTestData.CreateSetAsync(me, 1, kind: QuestionSetKind.Essay);

        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand { QuestionSetId = essay.Id, NewCardsPerDay = 5 }),
            ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED);
        (await CountAsync<ReviewLimit>()).Should().Be(0);
    }

    [Test]
    public async Task Put_BothIds_FailsValidation()
    {
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Thư mục" });

        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand { FolderId = folderId, QuestionSetId = set.Id, NewCardsPerDay = 5 }),
            ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand { NewCardsPerDay = 5 }), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => SendAsync(new GetReviewLimitQuery()), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => SendAsync(new GetReviewLimitQuery { FolderId = folderId, QuestionSetId = set.Id }),
            ErrorCodes.COMMON_INVALID_MODEL);
    }

    [TestCase(10000, null)]
    [TestCase(null, 10000)]
    [TestCase(-1, null)]
    [TestCase(null, -1)]
    public async Task Put_OutOfRange_FailsValidation(int? newCards, int? maxReviews)
    {
        await RunAsUserWithPlanAsync();
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Thư mục" });

        await ShouldFailWith(() => SendAsync(new UpdateReviewLimitCommand
            {
                FolderId = folderId, NewCardsPerDay = newCards, MaxReviewsPerDay = maxReviews
            }), ErrorCodes.COMMON_INVALID_MODEL);
    }

    [Test]
    public async Task Put_At9999_IsAccepted()
    {
        await RunAsUserWithPlanAsync();
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Thư mục" });

        ReviewLimitDto result = await SendAsync(new UpdateReviewLimitCommand
        {
            FolderId = folderId, NewCardsPerDay = 9999, MaxReviewsPerDay = 0
        });

        result.NewCardsPerDay.Should().Be(9999);
        result.MaxReviewsPerDay.Should().Be(0);
    }
}
