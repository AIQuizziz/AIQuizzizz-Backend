using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

public class EssayDataModelTests : BaseTestFixture
{
    [Test]
    public async Task ShouldPersistEssayKindAndAnswer()
    {
        Guid userId = await RunAsDefaultUserAsync();
        QuestionSet set = new QuestionSet { Id = Guid.NewGuid(), Name = "Essay", Kind = QuestionSetKind.Essay };
        await AddAsync(set);
        Question question = new Question
        {
            Id = Guid.NewGuid(),
            QuestionSetId = set.Id,
            Type = QuestionType.Essay,
            QuestionText = "Explain DI",
            TextFormat = TextFormat.Markdown,
            DataJson = "{}"
        };
        await AddAsync(question);
        await AddAsync(new UserQuestionSetHistory
        {
            UserId = userId,
            QuestionId = question.Id,
            IsCorrect = true,
            AnswerText = "abc",
            AnswerFormat = TextFormat.PlainText
        });

        QuestionSet? savedSet = await FindAsync<QuestionSet>(set.Id);
        Question? savedQuestion = await FindAsync<Question>(question.Id);
        UserQuestionSetHistory? history = await FindAsync<UserQuestionSetHistory>(userId, question.Id);

        savedSet!.Kind.Should().Be(QuestionSetKind.Essay);
        savedQuestion!.Type.Should().Be(QuestionType.Essay);
        history!.AnswerText.Should().Be("abc");
        history.AnswerFormat.Should().Be(TextFormat.PlainText);
        history.AnswerEditedAt.Should().BeNull();
    }

    [Test]
    public async Task ExistingSetsDefaultToQuiz()
    {
        await RunAsDefaultUserAsync();
        QuestionSet set = new QuestionSet { Id = Guid.NewGuid(), Name = "Quiz" };
        await AddAsync(set);

        QuestionSet? saved = await FindAsync<QuestionSet>(set.Id);

        saved!.Kind.Should().Be(QuestionSetKind.Quiz);
    }
}
