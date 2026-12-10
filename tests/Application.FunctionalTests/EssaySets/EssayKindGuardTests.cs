using CleanArchitectureBase.Application.Classes;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.QuestionSets.Commands;
using CleanArchitectureBase.Application.QuestionSets.Dtos;
using CleanArchitectureBase.Application.QuestionSets.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using FluentAssertions.Specialized;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

/// <summary>Bộ tự luận không được lọt vào các luồng trắc nghiệm (tìm kiếm, học, lớp, thư mục, đánh giá...)</summary>
public class EssayKindGuardTests : BaseTestFixture
{
    private static async Task<(QuestionSet Set, Question Question)> CreateSetAsync(Guid userId, QuestionSetKind kind, string name)
    {
        QuestionSet set = new QuestionSet
        {
            Id = Guid.NewGuid(),
            Name = name,
            Kind = kind,
            CreatedBy = userId,
            VisibilityMode = QuestionSetVisibilityMode.Public
        };
        await AddAsync(set);
        await AddAsync(new QuestionSetUser { UserId = userId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.Owner });

        Question question = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = set.Id,
            Type = kind == QuestionSetKind.Essay ? QuestionType.Essay : QuestionType.MultipleChoice,
            QuestionText = "Câu hỏi",
            TextFormat = TextFormat.Markdown,
            DataJson = kind == QuestionSetKind.Essay ? "{}" : "{\"Answer\":\"A\"}"
        };
        await AddAsync(question);
        return (set, question);
    }

    private static async Task ShouldRejectAsync(Func<Task> action)
    {
        ExceptionAssertions<ErrorCodeException> ex = await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED);
    }

    [Test]
    public async Task SearchPublic_ExcludesEssaySets()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId, QuestionSetKind.Quiz, "Bộ trắc nghiệm");

        PaginatedList<QuestionSetForListResponseDto> result = await SendAsync(new SearchPublicQuestionSetQuery { PageSize = 50 });

        result.Items.Should().Contain(x => x.Id == quiz.Set.Id);
        result.Items.Should().NotContain(x => x.Id == essay.Set.Id);
    }

    [Test]
    public async Task SearchOwnAndShared_ExcludesEssaySets()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId, QuestionSetKind.Quiz, "Bộ trắc nghiệm");

        PaginatedList<QuestionSetForListResponseDto> result = await SendAsync(new SearchOwnAndSharedQuestionSetQuery { FilterBy = "CreatedByMe", PageSize = 50 });

        result.Items.Should().Contain(x => x.Id == quiz.Set.Id);
        result.Items.Should().NotContain(x => x.Id == essay.Set.Id);
    }

    [Test]
    public async Task SearchRecent_ExcludesEssaySets()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId, QuestionSetKind.Quiz, "Bộ trắc nghiệm");
        await AddAsync(new UserQuestionSetAccessHistory { UserId = userId, QuestionSetId = essay.Set.Id, LastAccess = DateTimeOffset.UtcNow });
        await AddAsync(new UserQuestionSetAccessHistory { UserId = userId, QuestionSetId = quiz.Set.Id, LastAccess = DateTimeOffset.UtcNow });

        PaginatedList<QuestionSetForListResponseDto> result = await SendAsync(new SearchRecentQuestionSetQuery { PageSize = 50 });

        result.Items.Should().Contain(x => x.Id == quiz.Set.Id);
        result.Items.Should().NotContain(x => x.Id == essay.Set.Id);
    }

    [Test]
    public async Task UpdateLearnHistory_RejectsEssaySet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");

        await ShouldRejectAsync(() => SendAsync(new UpdateQuestionSetHistoryCommand
        {
            QuestionSetId = essay.Set.Id,
            Questions = new List<QuestionHistoryUpdate> { new() { QuestionId = essay.Question.Id, IsCorrect = true } }
        }));
    }

    [Test]
    public async Task UpdateLearnHistory_IgnoresQuestionsOutsideTheSet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId, QuestionSetKind.Quiz, "Bộ trắc nghiệm");

        await SendAsync(new UpdateQuestionSetHistoryCommand
        {
            QuestionSetId = quiz.Set.Id,
            Questions = new List<QuestionHistoryUpdate>
            {
                new() { QuestionId = quiz.Question.Id, IsCorrect = true },
                new() { QuestionId = essay.Question.Id, IsCorrect = true }
            }
        });

        (await FindAsync<UserQuestionSetHistory>(userId, quiz.Question.Id)).Should().NotBeNull();
        (await FindAsync<UserQuestionSetHistory>(userId, essay.Question.Id)).Should().BeNull();
    }

    [Test]
    public async Task ResetLearnHistory_RejectsEssaySet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");

        await ShouldRejectAsync(() => SendAsync(new ResetQuestionSetHistoryCommand { QuestionSetId = essay.Set.Id }));
    }

    [Test]
    public async Task ResetLearnHistory_KeepsEssayAnswers()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        await AddAsync(new UserQuestionSetHistory
        {
            UserId = userId,
            QuestionId = essay.Question.Id,
            IsCorrect = true,
            AnswerText = "Bài làm của tôi",
            AnswerFormat = TextFormat.PlainText
        });

        await ShouldRejectAsync(() => SendAsync(new ResetQuestionSetHistoryCommand { QuestionSetId = essay.Set.Id }));

        UserQuestionSetHistory? history = await FindAsync<UserQuestionSetHistory>(userId, essay.Question.Id);
        history.Should().NotBeNull();
        history!.AnswerText.Should().Be("Bài làm của tôi");
    }

    [Test]
    public async Task LearnQuestions_RejectsEssaySet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");

        await ShouldRejectAsync(() => SendAsync(new GetQuestionSetLearnQuestionsQuery
        {
            QuestionSetId = essay.Set.Id,
            QuestionCount = 5
        }));
    }

    [Test]
    public async Task AddToClass_RejectsEssaySet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        Class classEntity = new Class { Name = "Lớp" };
        await AddAsync(classEntity);
        await AddAsync(new ClassUser { UserId = userId, ClassId = classEntity.Id, ShareMode = ClassShareMode.Owner });

        await ShouldRejectAsync(() => SendAsync(new AddQuestionSetToClassCommand
        {
            ClassId = classEntity.Id,
            QuestionSetId = essay.Set.Id
        }));
    }

    [Test]
    public async Task AddToFolder_RejectsEssaySet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Thư mục" });

        await ShouldRejectAsync(() => SendAsync(new AddQuestionSetToFolderCommand
        {
            FolderId = folderId,
            QuestionSetId = essay.Set.Id
        }));
    }

    [Test]
    public async Task CreateRating_RejectsEssaySet()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) essay = await CreateSetAsync(userId, QuestionSetKind.Essay, "Bộ tự luận");

        await ShouldRejectAsync(() => SendAsync(new CreateRatingCommand { QuestionSetId = essay.Set.Id, Rating = 5 }));
    }

    [Test]
    public async Task QuizSet_StillWorksWithGuards()
    {
        Guid userId = await RunAsUserWithPlanAsync();
        (QuestionSet Set, Question Question) quiz = await CreateSetAsync(userId, QuestionSetKind.Quiz, "Bộ trắc nghiệm");

        await SendAsync(new ResetQuestionSetHistoryCommand { QuestionSetId = quiz.Set.Id });
        Guid ratedId = await SendAsync(new CreateRatingCommand { QuestionSetId = quiz.Set.Id, Rating = 4 });

        ratedId.Should().Be(quiz.Set.Id);
    }
}
