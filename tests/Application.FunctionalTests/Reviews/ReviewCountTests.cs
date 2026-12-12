using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ReviewCountTests : BaseTestFixture
{
    // 12:00 trưa 11/12 giờ VN; ngày ôn = [21:00Z 10/12, 21:00Z 11/12)
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private const string PlayableFlashcard = "{\"v\":1,\"back\":{\"meanings\":[{\"definition\":\"con mèo\"}]}}";
    private const string DraftFlashcard = "{\"v\":1,\"back\":{\"meanings\":[]}}";

    private static async Task<List<Question>> QuestionsOf(QuestionSet set)
    {
        return await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order));
    }

    private static async Task<ReviewCountItemDto> CountSet(Guid setId)
    {
        ReviewCountsDto result = await SendAsync(new GetReviewCountsQuery { QuestionSetIds = new List<Guid> { setId } });
        return result.Sets.Single(s => s.Id == setId);
    }

    [Test]
    public async Task Counts_NewIsCappedByDailyLimit()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 30);
        await AddAsync(new UserReviewSetting { UserId = me, NewCardsPerDay = 20 });
        List<Question> questions = await QuestionsOf(set);
        for (int i = 0; i < 5; i++)
        {
            await ReviewTestData.AddLogAsync(me, questions[i].Id, ReviewState.New, Now.AddHours(-1));
        }

        ReviewCountItemDto count = await CountSet(set.Id);

        count.New.Should().Be(15);
        count.Due.Should().Be(0);
    }

    [Test]
    public async Task Counts_DueIncludesLearningAndCapsReview()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 6);
        await AddAsync(new UserReviewSetting { UserId = me, MaxReviewsPerDay = 2 });
        List<Question> q = await QuestionsOf(set);
        for (int i = 0; i < 3; i++)
        {
            await ReviewTestData.AddReviewAsync(me, q[i].Id, ReviewState.Review, Now.AddDays(-1));
        }

        await ReviewTestData.AddReviewAsync(me, q[3].Id, ReviewState.Relearning, Now.AddMinutes(-5));
        await ReviewTestData.AddReviewAsync(me, q[4].Id, ReviewState.Relearning, Now.AddMinutes(5));
        await ReviewTestData.AddReviewAsync(me, q[5].Id, ReviewState.Review, Now.AddDays(2));

        ReviewCountItemDto count = await CountSet(set.Id);

        count.Due.Should().Be(4);
        count.New.Should().Be(0);
    }

    [Test]
    public async Task Counts_ExcludesDraftFlashcardsDeletedAndEssay()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        await ReviewTestData.AddQuestionAsync(set, 1, QuestionType.LanguageFlashcard, PlayableFlashcard);
        await ReviewTestData.AddQuestionAsync(set, 2, QuestionType.LanguageFlashcard, DraftFlashcard);
        Question deleted = await ReviewTestData.AddQuestionAsync(set, 3);
        deleted.IsDeleted = true;
        await UpdateAsync(deleted);
        await ReviewTestData.AddReviewAsync(me, deleted.Id, ReviewState.Review, Now.AddDays(-1));

        QuestionSet essay = await ReviewTestData.CreateSetAsync(me, 2, kind: QuestionSetKind.Essay);
        List<Question> essayQuestions = await QuestionsOf(essay);
        await ReviewTestData.AddReviewAsync(me, essayQuestions[0].Id, ReviewState.Review, Now.AddDays(-1));

        ReviewCountItemDto count = await CountSet(set.Id);
        ReviewCountItemDto essayCount = await CountSet(essay.Id);

        count.New.Should().Be(2);
        count.Due.Should().Be(0);
        essayCount.New.Should().Be(0);
        essayCount.Due.Should().Be(0);
    }

    [Test]
    public async Task Counts_LostAccess_ReturnsZero()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet privateSet = await ReviewTestData.CreateSetAsync(other, 2);
        Guid me = await RunAsDefaultUserAsync();
        List<Question> q = await QuestionsOf(privateSet);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Review, Now.AddDays(-1));

        ReviewCountItemDto count = await CountSet(privateSet.Id);
        ReviewDueSummaryDto summary = await SendAsync(new GetReviewDueSummaryQuery());

        count.New.Should().Be(0);
        count.Due.Should().Be(0);
        summary.Due.Should().Be(0);
        summary.SetCount.Should().Be(0);
    }

    [Test]
    public async Task Counts_Folder_DedupesAndSkipsNonMember()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet publicOfOther = await ReviewTestData.CreateSetAsync(other, 2, QuestionSetVisibilityMode.Public);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet mine = await ReviewTestData.CreateSetAsync(me, 3);
        List<Question> mineQuestions = await QuestionsOf(mine);
        await ReviewTestData.AddReviewAsync(me, mineQuestions[0].Id, ReviewState.Review, Now.AddDays(-1));

        Folder folder = await CreateFolderAsync(me, "Của tôi");
        await AddAsync(new FolderQuestionSet { FolderId = folder.Id, QuestionSetId = mine.Id });
        await AddAsync(new FolderQuestionSet { FolderId = folder.Id, QuestionSetId = publicOfOther.Id });
        Folder notMine = await CreateFolderAsync(other, "Của người khác");
        await AddAsync(new FolderQuestionSet { FolderId = notMine.Id, QuestionSetId = mine.Id });

        ReviewCountsDto result = await SendAsync(new GetReviewCountsQuery
        {
            QuestionSetIds = new List<Guid> { mine.Id },
            FolderIds = new List<Guid> { folder.Id, notMine.Id }
        });

        result.Folders.Should().ContainSingle();
        ReviewCountItemDto folderCount = result.Folders.Single();
        folderCount.Id.Should().Be(folder.Id);
        folderCount.New.Should().Be(4);
        folderCount.Due.Should().Be(1);
        result.Sets.Single().New.Should().Be(2);
    }

    [Test]
    public async Task Counts_FolderIncludesSubtree()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet x = await ReviewTestData.CreateSetAsync(me, 2, name: "X");
        QuestionSet y = await ReviewTestData.CreateSetAsync(me, 3, name: "Y");
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = b });
        await AddAsync(new FolderQuestionSet { FolderId = a, QuestionSetId = x.Id });
        await AddAsync(new FolderQuestionSet { FolderId = b, QuestionSetId = y.Id });
        await AddAsync(new FolderQuestionSet { FolderId = b, QuestionSetId = x.Id });
        List<Question> yq = await QuestionsOf(y);
        await ReviewTestData.AddReviewAsync(me, yq[0].Id, ReviewState.Review, Now.AddDays(-1));

        ReviewCountsDto result = await SendAsync(new GetReviewCountsQuery { FolderIds = new List<Guid> { a, b, c } });

        // X (2 câu) tính một lần dù nằm ở cả A và B; Y có 3 câu, 1 câu đã có lịch
        result.Folders.Single(f => f.Id == a).New.Should().Be(4);
        result.Folders.Single(f => f.Id == a).Due.Should().Be(1);
        result.Folders.Single(f => f.Id == b).New.Should().Be(4);
        result.Folders.Single(f => f.Id == c).New.Should().Be(0);
        result.Folders.Single(f => f.Id == c).Due.Should().Be(0);
    }

    [Test]
    public async Task Counts_FolderViaParentShare_SkipsFolderWithoutAccess()
    {
        SetUtcNow(Now);
        Guid memberId = await RunAsUserWithPlanAsync(email: "member-count@local");
        Guid ownerId = await RunAsUserWithPlanAsync(email: "owner-count@local");
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        await AddAsync(new FolderQuestionSet { FolderId = b, QuestionSetId = set.Id });
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = b,
            SharingModels = new List<UpsertSharingModelDto> { new() { SharingUserId = memberId, ShareMode = "ViewOnly" } }
        });

        await RunAsUserAsync("member-count@local", "Sa@1234", []);
        ReviewCountsDto result = await SendAsync(new GetReviewCountsQuery { FolderIds = new List<Guid> { a, b } });

        // chỉ được chia sẻ B: A không có quyền nên bỏ qua
        result.Folders.Should().ContainSingle().Which.Id.Should().Be(b);
        result.Folders.Single().New.Should().Be(2);
    }

    [Test]
    public async Task DueSummary_CountsSets()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 2);
        QuestionSet b = await ReviewTestData.CreateSetAsync(me, 2);
        List<Question> qa = await QuestionsOf(a);
        List<Question> qb = await QuestionsOf(b);
        await ReviewTestData.AddReviewAsync(me, qa[0].Id, ReviewState.Review, Now.AddDays(-1));
        await ReviewTestData.AddReviewAsync(me, qa[1].Id, ReviewState.Learning, Now.AddMinutes(-1));
        await ReviewTestData.AddReviewAsync(me, qb[0].Id, ReviewState.Review, Now.AddHours(1));
        await ReviewTestData.AddReviewAsync(me, qb[1].Id, ReviewState.Review, Now.AddDays(3));

        ReviewDueSummaryDto summary = await SendAsync(new GetReviewDueSummaryQuery());

        summary.Due.Should().Be(3);
        summary.SetCount.Should().Be(2);
    }

    [Test]
    public async Task DayState_CountsLogsInsideWindowOnly()
    {
        // 22:00Z = 05:00 sáng 12/12 giờ VN: ngày ôn mới bắt đầu lúc 21:00Z
        DateTimeOffset now = new DateTimeOffset(2026, 12, 11, 22, 0, 0, TimeSpan.Zero);
        SetUtcNow(now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 30);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddLogAsync(me, q[0].Id, ReviewState.New, new DateTimeOffset(2026, 12, 11, 20, 59, 0, TimeSpan.Zero));
        await ReviewTestData.AddLogAsync(me, q[1].Id, ReviewState.New, new DateTimeOffset(2026, 12, 11, 21, 30, 0, TimeSpan.Zero));

        ReviewCountItemDto count = await CountSet(set.Id);

        count.New.Should().Be(19);
    }

    private static async Task<Folder> CreateFolderAsync(Guid ownerId, string name)
    {
        Folder folder = new Folder { Id = Guid.NewGuid(), Name = name };
        await AddFolderWithClosureAsync(folder);
        await AddAsync(new FolderUser { UserId = ownerId, FolderId = folder.Id, ShareMode = FolderShareMode.Owner });
        return folder;
    }
}
