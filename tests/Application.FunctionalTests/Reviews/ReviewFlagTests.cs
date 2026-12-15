using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.Reviews.Flags;
using CleanArchitectureBase.Application.Reviews.Limits;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

/// <summary>Tạm ngưng / hoãn / bỏ leech qua API Flags và việc loại thẻ có cờ khỏi phiên, Counts, Due</summary>
public class ReviewFlagTests : BaseTestFixture
{
    // 12:00 trưa 11/12 giờ VN; ngày ôn = [21:00Z 10/12, 21:00Z 11/12)
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private static async Task<List<Question>> QuestionsOf(QuestionSet set)
    {
        return await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order));
    }

    private static Task<ReviewSessionDto> SetSession(Guid setId)
    {
        return SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = setId });
    }

    private static Task<List<ReviewFlagDto>> Flag(string action, params Guid[] questionIds)
    {
        return SendAsync(new UpdateReviewFlagsCommand { QuestionIds = questionIds.ToList(), Action = action });
    }

    private static Task<List<ReviewFlagDto>> GetFlags(Guid setId)
    {
        return SendAsync(new GetReviewFlagsQuery { QuestionSetId = setId });
    }

    private static List<Guid> Ids(ReviewSessionDto session) => session.Cards.Select(c => c.Question.Id).ToList();

    private static async Task ShouldFailWith(Func<Task> action, string code)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(code);
    }

    private static async Task<UserQuestionReview> ReviewRow(Guid userId, Guid questionId)
    {
        return (await QueryListAsync<UserQuestionReview>(r => r.Where(x => x.UserId == userId && x.QuestionId == questionId))).Single();
    }

    [Test]
    public async Task Suspend_NewAndDueCards_DisappearEverywhere()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 4);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[2].Id, ReviewState.Review, Now.AddDays(-2));
        await ReviewTestData.AddReviewAsync(me, q[3].Id, ReviewState.Review, Now.AddDays(-1));
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddAsync(new FolderQuestionSet { FolderId = folderId, QuestionSetId = set.Id });

        List<ReviewFlagDto> result = await Flag("Suspend", q[0].Id, q[2].Id);

        ReviewSessionDto setSession = await SetSession(set.Id);
        ReviewSessionDto folderSession = await SendAsync(new GetReviewSessionQuery { Scope = "Folder", Id = folderId });
        ReviewSessionDto dueSession = await SendAsync(new GetReviewSessionQuery { Scope = "Due" });
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery
        {
            QuestionSetIds = new List<Guid> { set.Id }, FolderIds = new List<Guid> { folderId }
        });
        ReviewDueSummaryDto due = await SendAsync(new GetReviewDueSummaryQuery());

        result.Should().HaveCount(2).And.OnlyContain(f => f.Suspended && !f.Buried && !f.IsLeech);
        Ids(setSession).Should().BeEquivalentTo(new[] { q[1].Id, q[3].Id });
        Ids(folderSession).Should().BeEquivalentTo(new[] { q[1].Id, q[3].Id });
        Ids(dueSession).Should().Equal(q[3].Id);
        counts.Sets.Single().New.Should().Be(1);
        counts.Sets.Single().Due.Should().Be(1);
        counts.Folders.Single().New.Should().Be(1);
        counts.Folders.Single().Due.Should().Be(1);
        due.Due.Should().Be(1);
    }

    [Test]
    public async Task Unsuspend_RestoresWithSameSchedule()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Review, Now.AddDays(-1), stability: 7.5);
        UserQuestionReview before = await ReviewRow(me, q[0].Id);

        await Flag("Suspend", q[0].Id);
        ReviewSessionDto suspended = await SetSession(set.Id);
        List<ReviewFlagDto> result = await Flag("Unsuspend", q[0].Id);
        ReviewSessionDto restored = await SetSession(set.Id);

        UserQuestionReview after = await ReviewRow(me, q[0].Id);
        suspended.Cards.Should().BeEmpty();
        result.Should().BeEmpty();
        Ids(restored).Should().Equal(q[0].Id);
        after.Due.Should().Be(before.Due);
        after.Stability.Should().Be(before.Stability);
        after.State.Should().Be(before.State);
        (await CountAsync<UserQuestionFlag>()).Should().Be(0);
    }

    [Test]
    public async Task SuspendLearningCard_ComesBackOverdue()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Relearning, Now.AddMinutes(-5));

        await Flag("Suspend", q[0].Id);
        ReviewSessionDto suspended = await SetSession(set.Id);
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery { QuestionSetIds = new List<Guid> { set.Id } });

        SetUtcNow(Now.AddDays(1));
        await Flag("Unsuspend", q[0].Id);
        ReviewSessionDto restored = await SetSession(set.Id);

        suspended.Cards.Should().BeEmpty();
        counts.Sets.Single().Due.Should().Be(0);
        restored.Cards.Should().ContainSingle();
        restored.Cards[0].Question.Id.Should().Be(q[0].Id);
        restored.Cards[0].State.Should().Be("Relearning");
    }

    [Test]
    public async Task Bury_HiddenUntilNextDayStart()
    {
        // 10:00 sáng 11/12 giờ VN; ngày ôn kết thúc 04:00 sáng 12/12 giờ VN = 21:00Z 11/12
        DateTimeOffset tenAm = new DateTimeOffset(2026, 12, 11, 3, 0, 0, TimeSpan.Zero);
        DateTimeOffset nextDayStart = new DateTimeOffset(2026, 12, 11, 21, 0, 0, TimeSpan.Zero);
        SetUtcNow(tenAm);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Review, tenAm.AddDays(-1));

        List<ReviewFlagDto> result = await Flag("Bury", q[0].Id);
        ReviewSessionDto buried = await SetSession(set.Id);
        UserQuestionFlag row = (await QueryListAsync<UserQuestionFlag>(f => f)).Single();

        SetUtcNow(nextDayStart.AddMinutes(-1));
        ReviewSessionDto stillBuried = await SetSession(set.Id);

        SetUtcNow(nextDayStart.AddMinutes(1));
        ReviewSessionDto back = await SetSession(set.Id);
        List<ReviewFlagDto> flags = await GetFlags(set.Id);

        result.Should().ContainSingle().Which.Buried.Should().BeTrue();
        row.BuriedUntil.Should().Be(nextDayStart);
        buried.Cards.Should().BeEmpty();
        stillBuried.Cards.Should().BeEmpty();
        Ids(back).Should().Equal(q[0].Id);
        flags.Should().BeEmpty();
    }

    [Test]
    public async Task Unbury_ReturnsImmediately()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Review, Now.AddDays(-1));

        await Flag("Bury", q[0].Id);
        ReviewSessionDto buried = await SetSession(set.Id);
        List<ReviewFlagDto> result = await Flag("unbury", q[0].Id);
        ReviewSessionDto back = await SetSession(set.Id);

        buried.Cards.Should().BeEmpty();
        result.Should().BeEmpty();
        Ids(back).Should().Equal(q[0].Id);
        (await CountAsync<UserQuestionFlag>()).Should().Be(0);
    }

    [Test]
    public async Task ClearLeech_KeepsLapses()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        List<Question> q = await QuestionsOf(set);
        UserQuestionReview review = await ReviewTestData.AddReviewAsync(me, q[0].Id, ReviewState.Review, Now.AddDays(3));
        review.Lapses = 9;
        await UpdateAsync(review);
        await AddAsync(new UserQuestionFlag { UserId = me, QuestionId = q[0].Id, IsLeech = true });

        List<ReviewFlagDto> result = await Flag("ClearLeech", q[0].Id);

        result.Should().BeEmpty();
        (await CountAsync<UserQuestionFlag>()).Should().Be(0);
        (await ReviewRow(me, q[0].Id)).Lapses.Should().Be(9);
    }

    [Test]
    public async Task GetFlags_ReturnsOnlyActiveFlagsWithLapses()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 3);
        List<Question> q = await QuestionsOf(set);
        UserQuestionReview leech = await ReviewTestData.AddReviewAsync(me, q[2].Id, ReviewState.Review, Now.AddDays(3));
        leech.Lapses = 9;
        await UpdateAsync(leech);
        await AddAsync(new UserQuestionFlag { UserId = me, QuestionId = q[0].Id, SuspendedAt = Now.AddDays(-1) });
        await AddAsync(new UserQuestionFlag { UserId = me, QuestionId = q[1].Id, BuriedUntil = Now.AddHours(-1) });
        await AddAsync(new UserQuestionFlag { UserId = me, QuestionId = q[2].Id, IsLeech = true });

        List<ReviewFlagDto> flags = await GetFlags(set.Id);

        flags.Should().HaveCount(2);
        ReviewFlagDto suspended = flags.Single(f => f.QuestionId == q[0].Id);
        suspended.Suspended.Should().BeTrue();
        suspended.Buried.Should().BeFalse();
        suspended.IsLeech.Should().BeFalse();
        suspended.Lapses.Should().Be(0);
        ReviewFlagDto leechFlag = flags.Single(f => f.QuestionId == q[2].Id);
        leechFlag.Suspended.Should().BeFalse();
        leechFlag.IsLeech.Should().BeTrue();
        leechFlag.Lapses.Should().Be(9);
    }

    [Test]
    public async Task Flags_ArePerUser()
    {
        SetUtcNow(Now);
        Guid memberId = await RunAsUserWithPlanAsync(email: "member-flag@local");
        Guid ownerId = await RunAsUserWithPlanAsync(email: "owner-flag@local");
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        await AddAsync(new FolderQuestionSet { FolderId = folderId, QuestionSetId = set.Id });
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = folderId,
            SharingModels = new List<UpsertSharingModelDto> { new() { SharingUserId = memberId, ShareMode = "ViewOnly" } }
        });
        await Flag("Suspend", q[0].Id);
        ReviewSessionDto ownerSession = await SetSession(set.Id);

        await RunAsUserAsync("member-flag@local", "Sa@1234", []);
        ReviewSessionDto memberSession = await SetSession(set.Id);
        List<ReviewFlagDto> memberFlags = await GetFlags(set.Id);

        Ids(ownerSession).Should().Equal(q[1].Id);
        Ids(memberSession).Should().BeEquivalentTo(new[] { q[0].Id, q[1].Id });
        memberFlags.Should().BeEmpty();
    }

    [Test]
    public async Task Put_RejectsWhenAnyQuestionNotReviewable()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet otherSet = await ReviewTestData.CreateSetAsync(other, 1);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet mine = await ReviewTestData.CreateSetAsync(me, 1);
        QuestionSet essay = await ReviewTestData.CreateSetAsync(me, 1, kind: QuestionSetKind.Essay);
        Guid mineId = (await QuestionsOf(mine))[0].Id;
        Guid otherId = (await QuestionsOf(otherSet))[0].Id;
        Guid essayId = (await QuestionsOf(essay))[0].Id;
        Question deletedQuestion = await ReviewTestData.AddQuestionAsync(mine, 1);
        deletedQuestion.IsDeleted = true;
        await UpdateAsync(deletedQuestion);

        await ShouldFailWith(() => Flag("Suspend", mineId, otherId), ErrorCodes.REVIEW_QUESTION_NOT_FOUND);
        await ShouldFailWith(() => Flag("Suspend", mineId, deletedQuestion.Id), ErrorCodes.REVIEW_QUESTION_NOT_FOUND);
        await ShouldFailWith(() => Flag("Suspend", mineId, essayId), ErrorCodes.REVIEW_QUESTION_NOT_FOUND);
        await ShouldFailWith(() => Flag("Suspend", mineId, Guid.NewGuid()), ErrorCodes.REVIEW_QUESTION_NOT_FOUND);
        await ShouldFailWith(() => Flag("Suspend", Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).ToArray()),
            ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => Flag("Suspend"), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => Flag("Delete", mineId), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => Flag("99", mineId), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => Flag("1", mineId), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => Flag("Suspend,Bury", mineId), ErrorCodes.COMMON_INVALID_MODEL);
        (await CountAsync<UserQuestionFlag>()).Should().Be(0);
    }

    [Test]
    public async Task GetFlags_ChecksSetAccess()
    {
        SetUtcNow(Now);
        Guid other = await RunAsDefaultUserAsync(1);
        QuestionSet otherSet = await ReviewTestData.CreateSetAsync(other, 1);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet essay = await ReviewTestData.CreateSetAsync(me, 1, kind: QuestionSetKind.Essay);

        await ShouldFailWith(() => GetFlags(otherSet.Id), ErrorCodes.COMMON_FORBIDDEN);
        await ShouldFailWith(() => GetFlags(essay.Id), ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED);
        await ShouldFailWith(() => GetFlags(Guid.NewGuid()), ErrorCodes.QUESTION_SET_NOT_FOUND);
    }

    [Test]
    public async Task SuspendedCards_DoNotUseLimitSlots()
    {
        SetUtcNow(Now);
        Guid me = await RunAsUserWithPlanAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 6);
        List<Question> q = await QuestionsOf(set);
        await ReviewTestData.AddReviewAsync(me, q[4].Id, ReviewState.Review, Now.AddDays(-2));
        await ReviewTestData.AddReviewAsync(me, q[5].Id, ReviewState.Review, Now.AddDays(-1));
        await SendAsync(new UpdateReviewLimitCommand { QuestionSetId = set.Id, NewCardsPerDay = 2, MaxReviewsPerDay = 1 });

        await Flag("Suspend", q[0].Id, q[1].Id, q[4].Id);
        ReviewSessionDto session = await SetSession(set.Id);
        ReviewCountsDto counts = await SendAsync(new GetReviewCountsQuery { QuestionSetIds = new List<Guid> { set.Id } });

        session.Cards.Where(c => c.State == "New").Select(c => c.Question.Id).Should().Equal(q[2].Id, q[3].Id);
        session.Cards.Where(c => c.State == "Review").Select(c => c.Question.Id).Should().Equal(q[5].Id);
        counts.Sets.Single().New.Should().Be(2);
        counts.Sets.Single().Due.Should().Be(1);
    }

    [Test]
    public async Task Flags_DoNotRequirePlan()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(me, 1);
        List<Question> q = await QuestionsOf(set);

        List<ReviewFlagDto> result = await Flag("Suspend", q[0].Id);
        List<ReviewFlagDto> flags = await GetFlags(set.Id);

        result.Should().ContainSingle().Which.Suspended.Should().BeTrue();
        flags.Should().ContainSingle().Which.QuestionId.Should().Be(q[0].Id);
    }
}
