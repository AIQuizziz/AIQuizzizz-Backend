using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.EssaySets.Commands;
using CleanArchitectureBase.Application.EssaySets.Dtos;
using CleanArchitectureBase.Application.EssaySets.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

public class EssayQuestionCrudTests : BaseTestFixture
{
    private static Task<Guid> CreateSetAsync() =>
        SendAsync(new CreateEssaySetCommand { Name = "Set", VisibilityMode = QuestionSetVisibilityMode.Public });

    private static Task<Guid> AddQuestionAsync(Guid setId, string content = "Câu hỏi", string format = "Markdown") =>
        SendAsync(new CreateEssayQuestionCommand { EssaySetId = setId, Content = content, Format = format });

    private static async Task<Guid> AddImageAsync(Guid ownerId)
    {
        Guid id = Guid.NewGuid();
        await AddAsync(new Media
        {
            Id = id, OwnerId = ownerId, Type = MediaType.Image, ObjectKey = $"img/{id}.webp", ContentType = "image/webp",
            ModerationStatus = MediaModerationStatus.Approved
        });
        return id;
    }

    private static async Task<string> ErrorOf(Func<Task> act) =>
        (await act.Should().ThrowAsync<ErrorCodeException>()).Which.Errors.Keys.First();

    [Test]
    public async Task Create_AppendsWithIncreasingOrder()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();

        Guid q1 = await AddQuestionAsync(setId, "a");
        Guid q2 = await AddQuestionAsync(setId, "b", "PlainText");

        Question? first = await FindAsync<Question>(q1);
        Question? second = await FindAsync<Question>(q2);
        first!.Type.Should().Be(QuestionType.Essay);
        first.Order.Should().Be(0);
        second!.Order.Should().Be(1);
        second.TextFormat.Should().Be(TextFormat.PlainText);
        (await FindAsync<QuestionSet>(setId))!.QuestionCount.Should().Be(2);
    }

    [Test]
    public async Task Create_ByViewerOnly_Forbidden()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();
        await RunAsDefaultUserAsync(1);

        (await ErrorOf(() => AddQuestionAsync(setId))).Should().Be(ErrorCodes.COMMON_FORBIDDEN);
    }

    [Test]
    public async Task Create_RejectsOver20000Chars()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();

        await FluentActions.Invoking(() => AddQuestionAsync(setId, new string('a', 20001))).Should().ThrowAsync<ErrorCodeException>();
        await AddQuestionAsync(setId, new string('a', 20000));
    }

    [Test]
    public async Task Create_RejectsWhitespaceAndBadFormat()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();

        await FluentActions.Invoking(() => AddQuestionAsync(setId, "   ")).Should().ThrowAsync<ErrorCodeException>();
        await FluentActions.Invoking(() => AddQuestionAsync(setId, "ok", "Docx")).Should().ThrowAsync<ErrorCodeException>();
    }

    [Test]
    public async Task Create_RejectsOthersMedia()
    {
        Guid other = await RunAsDefaultUserAsync(1);
        Guid image = await AddImageAsync(other);
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();

        (await ErrorOf(() => AddQuestionAsync(setId, $"![](media:{image})"))).Should().Be(ErrorCodes.ESSAY_MEDIA_NOT_ALLOWED);
    }

    [Test]
    public async Task Update_KeepsCollaboratorImage()
    {
        Guid owner = await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();
        Guid collaborator = await RunAsDefaultUserAsync(1);
        await AddAsync(new QuestionSetUser { UserId = collaborator, QuestionSetId = setId, ShareMode = QuestionSetUserShareMode.Editable });
        Guid image = await AddImageAsync(collaborator);
        Guid questionId = await AddQuestionAsync(setId, $"Xem ảnh ![](media:{image})");
        await RunAsUserAsync("test@local0", "Testing1234!", Array.Empty<string>());

        await SendAsync(new UpdateEssayQuestionCommand
        {
            EssaySetId = setId, QuestionId = questionId, Content = $"Sửa chữ ![](media:{image})", Format = "Markdown"
        });

        (await FindAsync<Question>(questionId))!.QuestionText.Should().Be($"Sửa chữ ![](media:{image})");
        owner.Should().NotBe(collaborator);
    }

    [Test]
    public async Task Update_BumpsVersion()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();
        Guid questionId = await AddQuestionAsync(setId, "v1");

        await SendAsync(new UpdateEssayQuestionCommand { EssaySetId = setId, QuestionId = questionId, Content = "v2", Format = "Html" });

        Question? question = await FindAsync<Question>(questionId);
        question!.Version.Should().Be(2);
        question.TextFormat.Should().Be(TextFormat.Html);
    }

    [Test]
    public async Task Delete_HidesQuestionFromDetail_AndDecrementsCount()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();
        Guid keep = await AddQuestionAsync(setId, "keep");
        Guid remove = await AddQuestionAsync(setId, "remove");

        await SendAsync(new DeleteEssayQuestionCommand { EssaySetId = setId, QuestionId = remove });

        EssaySetDetailDto detail = await SendAsync(new GetEssaySetDetailQuery { EssaySetId = setId });
        detail.Questions.Select(q => q.Id).Should().Equal(keep);
        (await FindAsync<QuestionSet>(setId))!.QuestionCount.Should().Be(1);
    }

    [Test]
    public async Task QuestionOfAnotherSet_NotFound()
    {
        await RunAsDefaultUserAsync();
        Guid setA = await CreateSetAsync();
        Guid setB = await CreateSetAsync();
        Guid questionInB = await AddQuestionAsync(setB);

        (await ErrorOf(() => SendAsync(new DeleteEssayQuestionCommand { EssaySetId = setA, QuestionId = questionInB })))
            .Should().Be(ErrorCodes.ESSAY_QUESTION_NOT_FOUND);
    }

    [Test]
    public async Task Reorder_SetsOrderByListIndex()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();
        Guid a = await AddQuestionAsync(setId, "a");
        Guid b = await AddQuestionAsync(setId, "b");
        Guid c = await AddQuestionAsync(setId, "c");

        await SendAsync(new ReorderEssayQuestionsCommand { EssaySetId = setId, QuestionIds = new List<Guid> { c, a, b } });

        EssaySetDetailDto detail = await SendAsync(new GetEssaySetDetailQuery { EssaySetId = setId });
        detail.Questions.Select(q => q.Id).Should().Equal(c, a, b);
    }

    [Test]
    public async Task Reorder_RejectsForeignOrMissingIds()
    {
        await RunAsDefaultUserAsync();
        Guid setId = await CreateSetAsync();
        Guid a = await AddQuestionAsync(setId, "a");
        Guid b = await AddQuestionAsync(setId, "b");

        await FluentActions.Invoking(() => SendAsync(new ReorderEssayQuestionsCommand
            {
                EssaySetId = setId, QuestionIds = new List<Guid> { a }
            }))
            .Should().ThrowAsync<ErrorCodeException>();
        await FluentActions.Invoking(() => SendAsync(new ReorderEssayQuestionsCommand
            {
                EssaySetId = setId, QuestionIds = new List<Guid> { a, b, Guid.NewGuid() }
            }))
            .Should().ThrowAsync<ErrorCodeException>();
    }
}
