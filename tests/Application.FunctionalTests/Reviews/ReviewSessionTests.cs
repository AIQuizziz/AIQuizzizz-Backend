using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ReviewSessionTests : BaseTestFixture
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private const string PlayableFlashcard = "{\"v\":1,\"back\":{\"meanings\":[{\"definition\":\"con mèo\"}]}}";

    private static async Task<List<Question>> QuestionsOf(QuestionSet set)
    {
        return await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order));
    }

    private static Task<ReviewSessionDto> SetSession(Guid setId)
    {
        return SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = setId });
    }

    private static async Task ShouldFailWith(Func<Task> action, string code)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(code);
    }

    [Test]
    public async Task SetSession_OrdersLearningThenMixesNewIntoReviews()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 7);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Learning, Now.AddMinutes(-1));
        for (int i = 1; i <= 4; i++)
        {
            await ReviewTestData.AddReviewAsync(me, q[i].Id, ReviewState.Review, Now.AddDays(-i));
        }

        ReviewSessionDto session = await SetSession(set.Id);

        session.Cards.Select(c => c.State).Should().Equal("Learning", "Review", "New", "Review", "New", "Review", "Review");
        session.Cards[0].Question.Id.Should().Be(q[0].Id);
        // câu ôn quá hạn lâu nhất trước
        session.Cards[1].Question.Id.Should().Be(q[4].Id);
        session.Cards[2].Question.Id.Should().Be(q[5].Id);
        session.Cards[4].Question.Id.Should().Be(q[6].Id);
        session.Title.Should().Be(set.Name);
    }

    [Test]
    public async Task SetSession_RespectsLimitsAndCap50()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 80);
        await AddAsync(new UserReviewSetting { UserId = me, NewCardsPerDay = 9999 });

        ReviewSessionDto big = await SetSession(set.Id);

        UserReviewSetting setting = (await FindAsync<UserReviewSetting>(me))!;
        setting.NewCardsPerDay = 3;
        await UpdateAsync(setting);
        ReviewSessionDto small = await SetSession(set.Id);

        big.Cards.Should().HaveCount(50);
        small.Cards.Should().HaveCount(3);
        small.NewRemaining.Should().Be(3);
    }

    [Test]
    public async Task DueSession_HasNoNewCards()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 3);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Review, Now.AddDays(-1));

        ReviewSessionDto session = await SendAsync(new GetReviewSessionQuery { Scope = "Due" });

        session.Cards.Should().ContainSingle().Which.Question.Id.Should().Be(q[0].Id);
    }

    [Test]
    public async Task FolderSession_OrdersNewBySetAddedTime()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet first = await ReviewTestData.CreateSetAsync(me, 2, name: "Thêm trước");
        QuestionSet second = await ReviewTestData.CreateSetAsync(me, 2, name: "Thêm sau");
        Folder folder = new Folder { Id = Guid.NewGuid(), Name = "Thư mục" };
        await AddFolderWithClosureAsync(folder);
        await AddAsync(new FolderUser { UserId = me, FolderId = folder.Id, ShareMode = FolderShareMode.Owner });
        // Created do interceptor audit gán theo đồng hồ: thêm bộ "first" vào thư mục trước
        SetUtcNow(Now.AddDays(-2));
        await AddAsync(new FolderQuestionSet { FolderId = folder.Id, QuestionSetId = first.Id });
        SetUtcNow(Now.AddDays(-1));
        await AddAsync(new FolderQuestionSet { FolderId = folder.Id, QuestionSetId = second.Id });
        SetUtcNow(Now);

        ReviewSessionDto session = await SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = folder.Id });

        session.Cards.Select(c => c.QuestionSetId).Should().Equal(first.Id, first.Id, second.Id, second.Id);
        session.Cards.Select(c => c.Question.Id).Should().OnlyHaveUniqueItems();
        session.Title.Should().Be("Thư mục");
    }

    [Test]
    public async Task Session_FolderIncludesSubfolders_NoDuplicates()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet x = await ReviewTestData.CreateSetAsync(me, 2, name: "X");
        QuestionSet y = await ReviewTestData.CreateSetAsync(me, 2, name: "Y");
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        // Created do interceptor audit gán theo đồng hồ: X vào A trước, Y vào B sau, X vào B cuối
        SetUtcNow(Now.AddDays(-3));
        await AddAsync(new FolderQuestionSet { FolderId = a, QuestionSetId = x.Id });
        SetUtcNow(Now.AddDays(-2));
        await AddAsync(new FolderQuestionSet { FolderId = b, QuestionSetId = y.Id });
        SetUtcNow(Now.AddDays(-1));
        await AddAsync(new FolderQuestionSet { FolderId = b, QuestionSetId = x.Id });
        SetUtcNow(Now);

        ReviewSessionDto session = await SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = a });

        // bộ ở chính A (Depth 0) lấy trước bộ ở thư mục con; X nằm ở cả hai chỉ tính một lần
        session.Cards.Select(c => c.QuestionSetId).Should().Equal(x.Id, x.Id, y.Id, y.Id);
        session.Cards.Select(c => c.Question.Id).Should().OnlyHaveUniqueItems();
        session.Title.Should().Be("A");
    }

    [Test]
    public async Task Session_FolderViaParentShare()
    {
        SetUtcNow(Now);
        Guid memberId = await RunAsUserWithPlanAsync(email: "member-review@local");
        Guid ownerId = await RunAsUserWithPlanAsync(email: "owner-review@local");
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        await AddAsync(new FolderQuestionSet { FolderId = b, QuestionSetId = set.Id });

        await RunAsUserAsync("member-review@local", "Sa@1234", []);
        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = b }), ErrorCodes.FOLDER_NOT_FOUND);

        await RunAsUserAsync("owner-review@local", "Sa@1234", []);
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = a,
            SharingModels = new List<UpsertSharingModelDto> { new() { SharingUserId = memberId, ShareMode = "ViewOnly" } }
        });

        await RunAsUserAsync("member-review@local", "Sa@1234", []);
        ReviewSessionDto session = await SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = b });

        session.Cards.Should().HaveCount(2);
        session.Title.Should().Be("B");
    }

    [Test]
    public async Task Session_PreviewMatchesScheduler()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);

        ReviewSessionDto session = await SetSession(set.Id);

        ReviewPreviewDto preview = session.Cards.Single().Preview;
        preview.AgainSeconds.Should().Be(60);
        preview.HardSeconds.Should().Be(330);
        preview.GoodSeconds.Should().Be(600);
        preview.EasySeconds.Should().Be(691200);
    }

    [Test]
    public async Task Session_RejectsWithoutPlan()
    {
        Guid me = await RunAsUserWithPlanAsync(canLearn: false);
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);

        await ShouldFailWith(() => SetSession(set.Id), ErrorCodes.PLAN_REQUIRE_PLAN);
    }

    [Test]
    public async Task Session_RejectsEssaySet()
    {
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet essay = await ReviewTestData.CreateSetAsync(me, 1, kind: QuestionSetKind.Essay);

        await ShouldFailWith(() => SetSession(essay.Id), ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED);
    }

    [Test]
    public async Task FolderSession_RejectsNonMember()
    {
        Guid other = await RunAsDefaultUserAsync(1);
        Folder folder = new Folder { Id = Guid.NewGuid(), Name = "Của người khác" };
        await AddFolderWithClosureAsync(folder);
        await AddAsync(new FolderUser { UserId = other, FolderId = folder.Id, ShareMode = FolderShareMode.Owner });
        await RunAsUserWithPlanAsync();

        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = folder.Id }), ErrorCodes.FOLDER_NOT_FOUND);
    }

    [Test]
    public async Task Session_RejectsInvalidScope()
    {
        await RunAsUserWithPlanAsync();

        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Everything" }), ErrorCodes.REVIEW_INVALID_SCOPE);
        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Set" }), ErrorCodes.REVIEW_INVALID_SCOPE);
    }

    [Test]
    public async Task Session_SkipsLearningDueLaterAndScheduledDraftFlashcard()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 2);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Learning, Now.AddMinutes(10));
        await ReviewTestData.AddReviewAsync(me, q[1].Id, ReviewState.Learning, Now.AddMinutes(30));
        Question draft = await ReviewTestData.AddQuestionAsync(set, 2, QuestionType.LanguageFlashcard, "{\"v\":1,\"back\":{\"meanings\":[]}}");
        await ReviewTestData.AddReviewAsync(me, draft.Id, ReviewState.Review, Now.AddDays(-1));

        ReviewSessionDto session = await SetSession(set.Id);
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery { QuestionSetIds = new List<Guid> { set.Id } });

        session.Cards.Select(c => c.Question.Id).Should().Equal(q[0].Id);
        counts.Sets.Single().Due.Should().Be(2);
    }

    [Test]
    public async Task Session_FlashcardIsQuizViewWithBack()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 0);
        await ReviewTestData.AddQuestionAsync(set, 0, QuestionType.LanguageFlashcard, PlayableFlashcard);

        ReviewSessionDto session = await SetSession(set.Id);

        ReviewCardDto card = session.Cards.Single();
        card.Question.OriginalType.Should().Be("LanguageFlashcard");
        card.Question.QuestionData.Flashcard.Should().NotBeNull();
    }
}
