using System.Text.Json;
using CleanArchitectureBase.Application.Command.UnitTests.Reviews;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.QuestionSets.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.QuestionSets.Queries;

/// <summary>API danh sách người học của một bộ câu hỏi: số liệu Học/Ôn tập theo người, không lộ email/UserId</summary>
public class QuestionSetLearnersTests : BaseTestFixture
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 17, 5, 0, 0, TimeSpan.Zero);

    private const string Password = "Testing1234!";
    private const string OwnerEmail = "owner@local";
    private const string LearnerEmail = "b.learner@example.com";
    private const string OwnerName = "Chủ bộ";

    private static Task<Guid> RunAsOwnerAsync() => RunAsUserAsync(OwnerEmail, Password, []);

    /// <summary>Tạo chủ bộ với FullName cố định (không dựa vào tên mặc định của harness)</summary>
    private static Task<Guid> CreateOwnerAsync() => CreateUserAsync(OwnerEmail, OwnerName);

    /// <summary>Tạo (hoặc lấy) user theo email, đặt FullName, rồi trả Id. Người dùng hiện tại đổi thành user này.</summary>
    private static async Task<Guid> CreateUserAsync(string email, string? fullName)
    {
        Guid userId = await RunAsUserAsync(email, Password, []);
        User? user = await FindAsync<User>(userId);
        user!.FullName = fullName;
        await UpdateAsync(user);
        return userId;
    }

    private static async Task<List<Question>> QuestionsOf(QuestionSet set)
    {
        return await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order));
    }

    private static Task AddHistoryAsync(Guid userId, Guid questionId, bool isCorrect)
    {
        return AddAsync(new UserQuestionSetHistory { UserId = userId, QuestionId = questionId, IsCorrect = isCorrect });
    }

    private static Task<QuestionSetLearnersDto> GetLearners(Guid setId)
    {
        return SendAsync(new GetQuestionSetLearnersQuery { QuestionSetId = setId });
    }

    [Test]
    public async Task Owner_SeesLearnersWithCounts()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 4);
        List<Question> q = await QuestionsOf(set);
        Guid learnerId = await CreateUserAsync(LearnerEmail, LearnerEmail);

        SetUtcNow(Now.AddHours(-2));
        await AddHistoryAsync(learnerId, q[0].Id, true);
        await AddHistoryAsync(learnerId, q[1].Id, true);
        await AddHistoryAsync(learnerId, q[2].Id, false);
        await ReviewTestData.AddReviewAsync(learnerId, q[0].Id, ReviewState.Review, Now.AddDays(-1), Now.AddDays(-3));
        await ReviewTestData.AddReviewAsync(learnerId, q[1].Id, ReviewState.Review, Now.AddDays(2), Now.AddDays(-1));
        await ReviewTestData.AddReviewAsync(ownerId, q[3].Id, ReviewState.Review, Now.AddHours(-1), Now.AddHours(-5));

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.TotalQuestions.Should().Be(4);
        result.Learners.Should().HaveCount(2);

        QuestionSetLearnerDto learner = result.Learners.Single(x => !x.IsMe);
        learner.DisplayName.Should().Be("b.learner");
        learner.LearnCorrect.Should().Be(2);
        learner.ReviewStarted.Should().Be(2);
        learner.ReviewDue.Should().Be(1);
        learner.LastActivity.Should().Be(Now.AddHours(-2));

        QuestionSetLearnerDto me = result.Learners.Single(x => x.IsMe);
        me.DisplayName.Should().Be(OwnerName);
        me.LearnCorrect.Should().Be(0);
        me.ReviewStarted.Should().Be(1);
        me.ReviewDue.Should().Be(1);
        me.LastActivity.Should().Be(Now.AddHours(-5));

        result.Learners[0].LastActivity.Should().Be(result.Learners.Max(x => x.LastActivity));
        result.Learners[0].DisplayName.Should().Be("b.learner");
    }

    [Test]
    public async Task Response_HasNoEmailOrUserId()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);
        Guid learnerId = await CreateUserAsync(LearnerEmail, LearnerEmail);
        await AddHistoryAsync(learnerId, q[0].Id, true);
        await ReviewTestData.AddReviewAsync(learnerId, q[1].Id, ReviewState.Review, Now.AddDays(-1));
        await AddHistoryAsync(ownerId, q[0].Id, true);

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);
        string json = JsonSerializer.Serialize(result);

        result.Learners.Should().HaveCount(2);
        json.Should().NotContain("@example.com");
        json.Should().NotContain(OwnerEmail);
        json.Should().NotContainEquivalentOf(learnerId.ToString());
        json.Should().NotContainEquivalentOf(ownerId.ToString());
    }

    [Test]
    public async Task SameUser_HistoryAndReview_OneRowNoDoubleCount()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 3);
        List<Question> q = await QuestionsOf(set);
        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");

        await AddHistoryAsync(learnerId, q[0].Id, true);
        await AddHistoryAsync(learnerId, q[1].Id, true);
        await AddHistoryAsync(learnerId, q[2].Id, false);
        await ReviewTestData.AddReviewAsync(learnerId, q[0].Id, ReviewState.Review, Now.AddDays(-1));
        await ReviewTestData.AddReviewAsync(learnerId, q[1].Id, ReviewState.Review, Now.AddDays(-2));

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.Learners.Should().ContainSingle();
        QuestionSetLearnerDto learner = result.Learners[0];
        learner.DisplayName.Should().Be("Bình");
        learner.LearnCorrect.Should().Be(2);
        learner.ReviewStarted.Should().Be(2);
        learner.ReviewDue.Should().Be(2);
    }

    [Test]
    public async Task DeletedQuestion_NotCounted()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 3);
        List<Question> q = await QuestionsOf(set);
        Question deleted = q[2];
        deleted.IsDeleted = true;
        await UpdateAsync(deleted);

        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");
        await AddHistoryAsync(learnerId, q[0].Id, true);
        await AddHistoryAsync(learnerId, deleted.Id, true);
        await ReviewTestData.AddReviewAsync(learnerId, deleted.Id, ReviewState.Review, Now.AddDays(-1));

        // Người chỉ học câu đã xoá thì không có trong danh sách
        Guid onlyDeletedId = await CreateUserAsync("c.learner@example.com", "Chi");
        await AddHistoryAsync(onlyDeletedId, deleted.Id, true);
        await ReviewTestData.AddReviewAsync(onlyDeletedId, deleted.Id, ReviewState.Review, Now.AddDays(-1));

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.TotalQuestions.Should().Be(2);
        result.Learners.Should().ContainSingle();
        QuestionSetLearnerDto learner = result.Learners[0];
        learner.DisplayName.Should().Be("Bình");
        learner.LearnCorrect.Should().Be(1);
        learner.ReviewStarted.Should().Be(0);
        learner.ReviewDue.Should().Be(0);
    }

    [Test]
    public async Task Suspended_OnlyAffectsOwner()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);
        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");

        foreach (Guid userId in new[] { ownerId, learnerId })
        {
            await ReviewTestData.AddReviewAsync(userId, q[0].Id, ReviewState.Review, Now.AddDays(-1));
            await ReviewTestData.AddReviewAsync(userId, q[1].Id, ReviewState.Review, Now.AddDays(-1));
        }

        // B tạm ngưng q0; chủ bộ chỉ có cờ leech ở q1 (không tạm ngưng) nên vẫn đến hạn
        await AddAsync(new UserQuestionFlag { UserId = learnerId, QuestionId = q[0].Id, SuspendedAt = Now.AddDays(-1) });
        await AddAsync(new UserQuestionFlag { UserId = ownerId, QuestionId = q[1].Id, IsLeech = true });

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        QuestionSetLearnerDto learner = result.Learners.Single(x => !x.IsMe);
        learner.ReviewStarted.Should().Be(2);
        learner.ReviewDue.Should().Be(1);

        QuestionSetLearnerDto me = result.Learners.Single(x => x.IsMe);
        me.ReviewStarted.Should().Be(2);
        me.ReviewDue.Should().Be(2);
    }

    [Test]
    public async Task Buried_OnlyAffectsOwner()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 3);
        List<Question> q = await QuestionsOf(set);
        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");

        foreach (Guid userId in new[] { ownerId, learnerId })
        {
            foreach (Question question in q)
            {
                await ReviewTestData.AddReviewAsync(userId, question.Id, ReviewState.Review, Now.AddDays(-1));
            }
        }

        // B đang hoãn q0; hoãn q1 đã hết hạn nên q1 vẫn đến hạn
        await AddAsync(new UserQuestionFlag { UserId = learnerId, QuestionId = q[0].Id, BuriedUntil = Now.AddHours(1) });
        await AddAsync(new UserQuestionFlag { UserId = learnerId, QuestionId = q[1].Id, BuriedUntil = Now.AddHours(-1) });

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        QuestionSetLearnerDto learner = result.Learners.Single(x => !x.IsMe);
        learner.ReviewStarted.Should().Be(3);
        learner.ReviewDue.Should().Be(2);

        QuestionSetLearnerDto me = result.Learners.Single(x => x.IsMe);
        me.ReviewStarted.Should().Be(3);
        me.ReviewDue.Should().Be(3);
    }

    [Test]
    public async Task LastActivity_ReviewNewerThanHistory_UsesLastReview()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);
        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");

        SetUtcNow(Now.AddDays(-3));
        await AddHistoryAsync(learnerId, q[0].Id, true);
        SetUtcNow(Now.AddDays(-2));
        await AddHistoryAsync(learnerId, q[1].Id, false);
        await ReviewTestData.AddReviewAsync(learnerId, q[0].Id, ReviewState.Review, Now.AddDays(1), Now.AddHours(-1));

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.Learners.Should().ContainSingle();
        result.Learners[0].LastActivity.Should().Be(Now.AddHours(-1));
    }

    [Test]
    public async Task NoActivity_NotListed()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);

        Guid editorId = await CreateUserAsync("editor@example.com", "Editor");
        await AddAsync(new QuestionSetUser { UserId = editorId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.Editable });

        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");
        await AddHistoryAsync(learnerId, q[0].Id, false);

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.Learners.Should().ContainSingle();
        result.Learners[0].DisplayName.Should().Be("Bình");
        result.Learners[0].IsMe.Should().BeFalse();
        result.Learners[0].LearnCorrect.Should().Be(0);
    }

    [Test]
    public async Task DeletedUser_NotListed()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);

        Guid learnerId = await CreateUserAsync(LearnerEmail, "Bình");
        await AddHistoryAsync(learnerId, q[0].Id, true);
        await ReviewTestData.AddReviewAsync(learnerId, q[1].Id, ReviewState.Review, Now.AddDays(-1));
        User? learner = await FindAsync<User>(learnerId);
        learner!.IsDeleted = true;
        await UpdateAsync(learner);

        SetUtcNow(Now);
        await RunAsOwnerAsync();
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.TotalQuestions.Should().Be(2);
        result.Learners.Should().BeEmpty();
    }

    [Test]
    public async Task NonEditor_Throws()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 1, QuestionSetVisibilityMode.Public);

        Guid viewerId = await CreateUserAsync("viewer@example.com", "Viewer");
        await AddAsync(new QuestionSetUser { UserId = viewerId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.ViewOnly });

        ExceptionAssertions<ErrorCodeException> ex = await FluentActions
            .Invoking(() => GetLearners(set.Id))
            .Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.USER_NOT_HAVE_PERMISSION);
    }

    [Test]
    public async Task MissingSet_ThrowsNotFound()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 1);
        set.IsDeleted = true;
        await UpdateAsync(set);

        ExceptionAssertions<ErrorCodeException> deleted = await FluentActions
            .Invoking(() => GetLearners(set.Id))
            .Should().ThrowAsync<ErrorCodeException>();
        deleted.Which.Errors.Should().ContainKey(ErrorCodes.QUESTION_SET_NOT_FOUND);

        ExceptionAssertions<ErrorCodeException> missing = await FluentActions
            .Invoking(() => GetLearners(Guid.NewGuid()))
            .Should().ThrowAsync<ErrorCodeException>();
        missing.Which.Errors.Should().ContainKey(ErrorCodes.QUESTION_SET_NOT_FOUND);
    }

    [Test]
    public async Task Editor_CanView()
    {
        Guid ownerId = await CreateOwnerAsync();
        QuestionSet set = await ReviewTestData.CreateSetAsync(ownerId, 2);
        List<Question> q = await QuestionsOf(set);
        await AddHistoryAsync(ownerId, q[0].Id, true);

        Guid editorId = await CreateUserAsync("editor@example.com", "Editor");
        await AddAsync(new QuestionSetUser { UserId = editorId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.Editable });
        await AddHistoryAsync(editorId, q[1].Id, true);

        SetUtcNow(Now);
        QuestionSetLearnersDto result = await GetLearners(set.Id);

        result.TotalQuestions.Should().Be(2);
        result.Learners.Should().HaveCount(2);
        result.Learners.Single(x => x.IsMe).DisplayName.Should().Be("Editor");
        result.Learners.Single(x => !x.IsMe).DisplayName.Should().Be(OwnerName);
    }

    [Test]
    public void DisplayName_Masking()
    {
        QuestionSetLearnerNames.MaskDisplayName(null).Should().Be("");
        QuestionSetLearnerNames.MaskDisplayName("  ").Should().Be("");
        QuestionSetLearnerNames.MaskDisplayName("@abc").Should().Be("");
        QuestionSetLearnerNames.MaskDisplayName("an.nguyen@gmail.com").Should().Be("an.nguyen");
        QuestionSetLearnerNames.MaskDisplayName("Admin").Should().Be("Admin");
        QuestionSetLearnerNames.MaskDisplayName(" Lan ").Should().Be("Lan");
    }
}
