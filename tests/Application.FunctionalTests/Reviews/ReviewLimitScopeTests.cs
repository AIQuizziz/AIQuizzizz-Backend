using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.Reviews.Commands;
using CleanArchitectureBase.Application.Reviews.Limits;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

/// <summary>Hạn mức theo bộ/thư mục áp vào phiên ôn, POST Counts và GET Due</summary>
public class ReviewLimitScopeTests : BaseTestFixture
{
    // 12:00 trưa 11/12 giờ VN; ngày ôn = [21:00Z 10/12, 21:00Z 11/12)
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private static async Task<List<Question>> QuestionsOf(QuestionSet set)
    {
        return await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order));
    }

    private static Task<ReviewSessionDto> FolderSession(Guid folderId)
    {
        return SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = folderId });
    }

    private static Task<ReviewSessionDto> SetSession(Guid setId)
    {
        return SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = setId });
    }

    /// <summary>Thêm bộ vào thư mục; Created do interceptor audit gán theo đồng hồ nên đặt giờ để giữ thứ tự thêm</summary>
    private static async Task AddToFolderAsync(Guid folderId, Guid setId, int minutesBeforeNow)
    {
        SetUtcNow(Now.AddMinutes(-minutesBeforeNow));
        await AddAsync(new FolderQuestionSet { FolderId = folderId, QuestionSetId = setId });
        SetUtcNow(Now);
    }

    private static Task SetFolderLimit(Guid folderId, int? newCards = null, int? reviews = null)
    {
        return SendAsync(new UpdateReviewLimitCommand { FolderId = folderId, NewCardsPerDay = newCards, MaxReviewsPerDay = reviews });
    }

    private static Task SetSetLimit(Guid setId, int? newCards = null, int? reviews = null)
    {
        return SendAsync(new UpdateReviewLimitCommand { QuestionSetId = setId, NewCardsPerDay = newCards, MaxReviewsPerDay = reviews });
    }

    private static int NewCount(ReviewSessionDto session) => session.Cards.Count(c => c.State == "New");

    private static int DueCount(ReviewSessionDto session) => session.Cards.Count(c => c.State != "New");

    [Test]
    public async Task FolderSession_RespectsChildSetNewLimit()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 10, name: "A");
        QuestionSet b = await ReviewTestData.CreateSetAsync(me, 10, name: "B");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddToFolderAsync(x, a.Id, 2);
        await AddToFolderAsync(x, b.Id, 1);
        await SetSetLimit(a.Id, newCards: 3);

        ReviewSessionDto session = await FolderSession(x);

        session.Cards.Count(c => c.QuestionSetId == a.Id).Should().Be(3);
        session.Cards.Count(c => c.QuestionSetId == b.Id).Should().Be(10);
        session.NewRemaining.Should().Be(20);
    }

    [Test]
    public async Task FolderSession_ParentLimitCapsChildren()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 10, name: "A");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddToFolderAsync(x, a.Id, 1);
        await SetFolderLimit(x, newCards: 4);
        await SetSetLimit(a.Id, newCards: 10);

        ReviewSessionDto session = await FolderSession(x);

        NewCount(session).Should().Be(4);
        session.NewRemaining.Should().Be(4);
    }

    [Test]
    public async Task ZeroParentLimit_BlocksFolderButNotDirectSet()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 5, name: "A");
        QuestionSet b = await ReviewTestData.CreateSetAsync(me, 2, name: "B");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        Guid f = await SendAsync(new CreateFolderCommand { FolderName = "F", ParentId = x });
        await AddToFolderAsync(f, a.Id, 2);
        await AddToFolderAsync(x, b.Id, 1);
        await SetFolderLimit(f, newCards: 0);
        await SetSetLimit(a.Id, newCards: 50);

        ReviewSessionDto folderSession = await FolderSession(x);
        ReviewSessionDto setSession = await SetSession(a.Id);

        folderSession.Cards.Should().NotContain(c => c.QuestionSetId == a.Id);
        folderSession.Cards.Count(c => c.QuestionSetId == b.Id).Should().Be(2);
        NewCount(setSession).Should().Be(5);
    }

    [Test]
    public async Task FolderAboveRootIsIgnored()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet b = await ReviewTestData.CreateSetAsync(me, 5, name: "B");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        Guid f = await SendAsync(new CreateFolderCommand { FolderName = "F", ParentId = x });
        await AddToFolderAsync(f, b.Id, 1);
        await SetFolderLimit(x, newCards: 0, reviews: 0);

        ReviewSessionDto session = await FolderSession(f);
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery { FolderIds = new List<Guid> { f, x } });

        NewCount(session).Should().Be(5);
        counts.Folders.Single(c => c.Id == f).New.Should().Be(5);
        counts.Folders.Single(c => c.Id == x).New.Should().Be(0);
    }

    [Test]
    public async Task SetInTwoSubfolders_CountedOnce()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 5, name: "A");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        Guid f1 = await SendAsync(new CreateFolderCommand { FolderName = "F1", ParentId = x });
        Guid f2 = await SendAsync(new CreateFolderCommand { FolderName = "F2", ParentId = x });
        await AddToFolderAsync(f1, a.Id, 2);
        await AddToFolderAsync(f2, a.Id, 1);
        await SetFolderLimit(f1, newCards: 2);
        await SetFolderLimit(f2, newCards: 0);

        ReviewSessionDto session = await FolderSession(x);
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery { FolderIds = new List<Guid> { x } });

        session.Cards.Should().HaveCount(2);
        session.Cards.Should().OnlyContain(c => c.QuestionSetId == a.Id);
        session.Cards.Select(c => c.Question.Id).Should().OnlyHaveUniqueItems();
        counts.Folders.Single().New.Should().Be(2);
    }

    [Test]
    public async Task SharedUser_NotAffectedByOwnerLimit()
    {
        SetUtcNow(Now);
        Guid memberId = await RunAsUserWithPlanAsync(email: "member-scope@local");
        Guid ownerId = await RunAsUserWithPlanAsync(email: "owner-scope@local");
        QuestionSet a = await ReviewTestData.CreateSetAsync(ownerId, 5, name: "A");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddToFolderAsync(x, a.Id, 1);
        await SetFolderLimit(x, newCards: 1);
        await SetSetLimit(a.Id, newCards: 0);
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = x,
            SharingModels = new List<UpsertSharingModelDto> { new() { SharingUserId = memberId, ShareMode = "ViewOnly" } }
        });
        ReviewSessionDto ownerSession = await FolderSession(x);

        await RunAsUserAsync("member-scope@local", "Sa@1234", []);
        ReviewSessionDto memberSession = await FolderSession(x);
        ReviewCountsDto memberCounts = await SendAsync(new GetReviewCountsQuery { FolderIds = new List<Guid> { x } });

        ownerSession.Cards.Should().BeEmpty();
        memberSession.Cards.Should().HaveCount(5);
        memberSession.NewRemaining.Should().Be(20);
        memberCounts.Folders.Single().New.Should().Be(5);
    }

    [Test]
    public async Task TodayLogsOfSetCountAgainstFolder()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 5, name: "A");
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddToFolderAsync(x, a.Id, 1);
        await SetFolderLimit(x, newCards: 3);

        ReviewSessionDto setSession = await SetSession(a.Id);
        foreach (ReviewCardDto card in setSession.Cards.Take(2))
        {
            await SendAsync(new SubmitReviewCommand
            {
                QuestionId = card.Question.Id, Rating = 3, ClientReviewId = Guid.NewGuid(), DurationMs = 1000
            });
        }

        ReviewSessionDto folderSession = await FolderSession(x);
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery { FolderIds = new List<Guid> { x } });

        NewCount(folderSession).Should().Be(1);
        folderSession.NewRemaining.Should().Be(1);
        counts.Folders.Single().New.Should().Be(1);
    }

    [Test]
    public async Task Counts_MatchSessionSizes()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        // A: 4 câu ôn đến hạn + 3 câu mới; B: 3 câu ôn đến hạn + 1 câu học lại + 5 câu mới
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 7, name: "A");
        QuestionSet b = await ReviewTestData.CreateSetAsync(me, 9, name: "B");
        List<Question> qa = await QuestionsOf(a);
        List<Question> qb = await QuestionsOf(b);
        for (int i = 0; i < 4; i++)
        {
            await ReviewTestData.AddReviewAsync(me, qa[i].Id, ReviewState.Review, Now.AddDays(-1 - 2 * i));
        }

        for (int i = 0; i < 3; i++)
        {
            await ReviewTestData.AddReviewAsync(me, qb[i].Id, ReviewState.Review, Now.AddDays(-2 - 2 * i));
        }

        await ReviewTestData.AddReviewAsync(me, qb[3].Id, ReviewState.Relearning, Now.AddMinutes(-1));

        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        Guid f = await SendAsync(new CreateFolderCommand { FolderName = "F", ParentId = x });
        await AddToFolderAsync(x, a.Id, 2);
        await AddToFolderAsync(f, b.Id, 1);
        await SetFolderLimit(x, newCards: 5, reviews: 4);
        await SetFolderLimit(f, newCards: 4);
        await SetSetLimit(a.Id, newCards: 2, reviews: 2);

        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery
        {
            QuestionSetIds = new List<Guid> { a.Id, b.Id },
            FolderIds = new List<Guid> { x, f }
        });
        Dictionary<Guid, ReviewSessionDto> sessions = new Dictionary<Guid, ReviewSessionDto>
        {
            [x] = await FolderSession(x),
            [f] = await FolderSession(f),
            [a.Id] = await SetSession(a.Id),
            [b.Id] = await SetSession(b.Id)
        };

        foreach (ReviewCountItemDto item in counts.Sets.Concat(counts.Folders))
        {
            item.New.Should().Be(NewCount(sessions[item.Id]), $"số mới của {item.Id}");
            item.Due.Should().Be(DueCount(sessions[item.Id]), $"số đến hạn của {item.Id}");
        }

        counts.Sets.Should().HaveCount(2);
        counts.Folders.Should().HaveCount(2);
        ReviewCountItemDto countX = counts.Folders.Single(c => c.Id == x);
        countX.New.Should().Be(5);
        countX.Due.Should().Be(5);
        counts.Folders.Single(c => c.Id == f).New.Should().Be(4);
        counts.Folders.Single(c => c.Id == f).Due.Should().Be(4);
        counts.Sets.Single(c => c.Id == a.Id).New.Should().Be(2);
        counts.Sets.Single(c => c.Id == a.Id).Due.Should().Be(2);
        counts.Sets.Single(c => c.Id == b.Id).New.Should().Be(5);
        counts.Sets.Single(c => c.Id == b.Id).Due.Should().Be(4);
    }

    [Test]
    public async Task DueScope_IgnoresFolderLimits_AppliesSetReviewLimits()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 5, name: "A");
        List<Question> qa = await QuestionsOf(a);
        for (int i = 0; i < 5; i++)
        {
            await ReviewTestData.AddReviewAsync(me, qa[i].Id, ReviewState.Review, Now.AddDays(-1 - i));
        }

        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddToFolderAsync(x, a.Id, 1);
        await SetFolderLimit(x, reviews: 1);
        await SetSetLimit(a.Id, reviews: 2);

        ReviewSessionDto dueSession = await SendAsync(new GetReviewSessionQuery { Scope = "Due" });
        ReviewDueSummaryDto summary = await SendAsync(new GetReviewDueSummaryQuery());
        ReviewSessionDto folderSession = await FolderSession(x);

        // quá hạn lâu nhất trước
        dueSession.Cards.Select(c => c.Question.Id).Should().Equal(qa[4].Id, qa[3].Id);
        dueSession.ReviewRemaining.Should().Be(200);
        summary.Due.Should().Be(2);
        summary.SetCount.Should().Be(1);
        folderSession.Cards.Should().ContainSingle().Which.Question.Id.Should().Be(qa[4].Id);
        folderSession.ReviewRemaining.Should().Be(1);
    }

    [Test]
    public async Task DueSummary_SetCountIgnoresAllocationOrder()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        await AddAsync(new UserReviewSetting { UserId = me, MaxReviewsPerDay = 5 });
        QuestionSet a = await ReviewTestData.CreateSetAsync(me, 5, name: "A");
        QuestionSet b = await ReviewTestData.CreateSetAsync(me, 3, name: "B");
        foreach (QuestionSet set in new[] { a, b })
        {
            List<Question> questions = await QuestionsOf(set);
            for (int i = 0; i < questions.Count; i++)
            {
                await ReviewTestData.AddReviewAsync(me, questions[i].Id, ReviewState.Review, Now.AddDays(-1 - i));
            }
        }

        ReviewDueSummaryDto summary = await SendAsync(new GetReviewDueSummaryQuery());

        summary.Due.Should().Be(5);
        summary.SetCount.Should().Be(2);
    }
}
