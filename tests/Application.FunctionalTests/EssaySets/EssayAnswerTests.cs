using System.Text.Json;
using MediatR;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.EssaySets.Commands;
using CleanArchitectureBase.Application.EssaySets.Dtos;
using CleanArchitectureBase.Application.EssaySets.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using CleanArchitectureBase.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

public class EssayAnswerTests : BaseTestFixture
{
    private Guid _setId;
    private Guid _questionId;

    private async Task<Guid> SetUpPublicQuestionAsync()
    {
        Guid owner = await RunAsUserAsync("owner@local", "Testing1234!", Array.Empty<string>());
        _setId = await SendAsync(new CreateEssaySetCommand { Name = "Set", VisibilityMode = QuestionSetVisibilityMode.Public });
        _questionId = await SendAsync(new CreateEssayQuestionCommand { EssaySetId = _setId, Content = "Đề", Format = "Markdown" });
        return owner;
    }

    private Task<Unit> AnswerAsync(string content = "Trả lời", string format = "PlainText") =>
        SendAsync(new CreateMyEssayAnswerCommand { EssaySetId = _setId, QuestionId = _questionId, Content = content, Format = format });

    private Task<EssayAnswerPageDto> GetAnswersAsync(int page = 1) =>
        SendAsync(new GetEssayAnswersQuery { EssaySetId = _setId, QuestionId = _questionId, PageNumber = page });

    private static async Task<string> ErrorOf(Func<Task> act) =>
        (await act.Should().ThrowAsync<ErrorCodeException>()).Which.Errors.Keys.First();

    [Test]
    public async Task Create_Twice_SecondFailsAlreadyAnswered()
    {
        await SetUpPublicQuestionAsync();
        Guid me = await RunAsDefaultUserAsync();

        await AnswerAsync();

        (await ErrorOf(() => AnswerAsync("lần 2"))).Should().Be(ErrorCodes.ESSAY_ALREADY_ANSWERED);
        UserQuestionSetHistory? row = await FindAsync<UserQuestionSetHistory>(me, _questionId);
        row!.AnswerText.Should().Be("Trả lời");
        row.IsCorrect.Should().BeTrue();
        row.AnswerFormat.Should().Be(TextFormat.PlainText);
    }

    [Test]
    public async Task Create_Concurrent_OnlyOneRowAndSecondGetsAlreadyAnswered()
    {
        await SetUpPublicQuestionAsync();
        Guid me = await RunAsDefaultUserAsync();

        // Request thứ nhất: ghi bài trong một transaction chưa commit (kết nối riêng)
        DbContextOptions<ApplicationDbContext> options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(GetConnectionString()).Options;
        await using ApplicationDbContext first = new ApplicationDbContext(options);
        await using IDbContextTransaction transaction = await first.Database.BeginTransactionAsync();
        first.UserQuestionSetHistories.Add(new UserQuestionSetHistory
        {
            UserId = me, QuestionId = _questionId, IsCorrect = true, AnswerText = "a", AnswerFormat = TextFormat.PlainText
        });
        await first.SaveChangesAsync();

        // Request thứ hai: chưa thấy bài kia nên vượt qua bước kiểm tra, INSERT phải chờ khoá của request thứ nhất
        Task<Unit> second = AnswerAsync("b");
        await Task.Delay(1500);
        second.IsCompleted.Should().BeFalse("INSERT trùng khoá phải chờ transaction kia");
        await transaction.CommitAsync();

        (await ErrorOf(() => second)).Should().Be(ErrorCodes.ESSAY_ALREADY_ANSWERED);
        List<UserQuestionSetHistory> rows = await QueryListAsync<UserQuestionSetHistory>(q => q.Where(h => h.UserId == me));
        rows.Should().ContainSingle().Which.AnswerText.Should().Be("a");
    }

    [Test]
    public async Task Create_RejectsWhitespaceOnly()
    {
        await SetUpPublicQuestionAsync();
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => AnswerAsync("  \n ")).Should().ThrowAsync<ErrorCodeException>();
    }

    [TestCase("<p></p>", "Html")]
    [TestCase("<p>&nbsp; </p><p><br></p>", "Html")]
    [TestCase("media:11111111-2222-3333-4444-555555555555", "PlainText")]
    public async Task Create_RejectsBlankContent(string content, string format)
    {
        await SetUpPublicQuestionAsync();
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => AnswerAsync(content, format)).Should().ThrowAsync<ErrorCodeException>();
    }

    [TestCase("a ![](https://evil.test/x.png)", "Markdown")]
    [TestCase("a\n![](http://evil.test/x.png)", "PlainText")]
    [TestCase("<p>a</p><img src=\"https://evil.test/x.png\">", "Html")]
    [TestCase("<p>a</p><IMG alt=x SRC='//evil.test/x.png'>", "Html")]
    public async Task Create_RejectsExternalImages(string content, string format)
    {
        await SetUpPublicQuestionAsync();
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => AnswerAsync(content, format)).Should().ThrowAsync<ErrorCodeException>();
    }

    [Test]
    public async Task Create_AcceptsImageOnly()
    {
        await SetUpPublicQuestionAsync();
        Guid me = await RunAsDefaultUserAsync();
        Guid image = Guid.NewGuid();
        await AddAsync(new Media
        {
            Id = image, OwnerId = me, Type = MediaType.Image, ObjectKey = $"img/{image}.webp", ContentType = "image/webp",
            ModerationStatus = MediaModerationStatus.Approved
        });

        await AnswerAsync($"![](media:{image})", "Markdown");

        EssayAnswerPageDto page = await GetAnswersAsync();
        page.Mine!.Content.Should().Be($"![](media:{image})");
        page.Media.Should().ContainKey(image);
    }

    [Test]
    public async Task Update_SetsEditedAt_DeleteAllowsAnswerAgain()
    {
        await SetUpPublicQuestionAsync();
        Guid me = await RunAsDefaultUserAsync();
        await AnswerAsync("v1");

        await SendAsync(new UpdateMyEssayAnswerCommand { EssaySetId = _setId, QuestionId = _questionId, Content = "v2", Format = "Markdown" });

        EssayAnswerPageDto page = await GetAnswersAsync();
        page.Mine!.Content.Should().Be("v2");
        page.Mine.Format.Should().Be("Markdown");
        page.Mine.EditedAt.Should().NotBeNull();

        await SendAsync(new DeleteMyEssayAnswerCommand { EssaySetId = _setId, QuestionId = _questionId });
        (await FindAsync<UserQuestionSetHistory>(me, _questionId)).Should().BeNull();

        await AnswerAsync("v3");
        (await FindAsync<UserQuestionSetHistory>(me, _questionId))!.AnswerEditedAt.Should().BeNull();
    }

    [Test]
    public async Task Update_WithoutAnswer_NotFound()
    {
        await SetUpPublicQuestionAsync();
        await RunAsDefaultUserAsync();

        (await ErrorOf(() => SendAsync(new UpdateMyEssayAnswerCommand
            {
                EssaySetId = _setId, QuestionId = _questionId, Content = "x", Format = "PlainText"
            })))
            .Should().Be(ErrorCodes.ESSAY_ANSWER_NOT_FOUND);
    }

    [Test]
    public async Task Answers_AreAnonymous()
    {
        await SetUpPublicQuestionAsync();
        Guid writer = await RunAsDefaultUserAsync(1);
        await AnswerAsync("bài của người khác");
        await RunAsDefaultUserAsync();

        EssayAnswerPageDto page = await GetAnswersAsync();

        string json = JsonSerializer.Serialize(page);
        json.Should().NotContain(writer.ToString());
        json.ToLowerInvariant().Should().NotContain("userid").And.NotContain("createdby").And.NotContain("fullname");
        page.Others.Items.Single().IsMine.Should().BeFalse();
        page.Others.Items.Single().Key.Should().HaveLength(16);
    }

    [Test]
    public async Task Answers_MinePinnedAndOthersNewestFirst_PageSize20()
    {
        await SetUpPublicQuestionAsync();
        for (int i = 0; i < 25; i++)
        {
            await RunAsDefaultUserAsync(100 + i);
            await AnswerAsync($"bài {i}");
        }
        await RunAsDefaultUserAsync();
        await AnswerAsync("của tôi");

        EssayAnswerPageDto page = await GetAnswersAsync();

        page.Mine!.Content.Should().Be("của tôi");
        page.Mine.IsMine.Should().BeTrue();
        page.Others.Items.Should().HaveCount(20);
        page.Others.TotalCount.Should().Be(25);
        page.Others.Items.Select(a => a.CreatedAt).Should().BeInDescendingOrder();
        page.Others.Items.Should().NotContain(a => a.IsMine);
        page.Others.Items.First().Content.Should().Be("bài 24");
    }

    [Test]
    public async Task Answers_Guest_CanReadPublicSet()
    {
        await SetUpPublicQuestionAsync();
        await RunAsDefaultUserAsync();
        await AnswerAsync("công khai");
        Logout();

        EssayAnswerPageDto page = await GetAnswersAsync();

        page.Mine.Should().BeNull();
        page.Others.Items.Single().Content.Should().Be("công khai");
    }

    [Test]
    public async Task LostAccess_CannotReadOrEditOwnAnswer()
    {
        await SetUpPublicQuestionAsync();
        await RunAsDefaultUserAsync();
        await AnswerAsync("trước khi khoá");
        await RunAsUserAsync("owner@local", "Testing1234!", Array.Empty<string>());
        await SendAsync(new UpdateEssaySetCommand { EssaySetId = _setId, Name = "Set", VisibilityMode = QuestionSetVisibilityMode.Private });
        await RunAsDefaultUserAsync();

        (await ErrorOf(() => GetAnswersAsync())).Should().Be(ErrorCodes.COMMON_FORBIDDEN);
        (await ErrorOf(() => SendAsync(new UpdateMyEssayAnswerCommand
            {
                EssaySetId = _setId, QuestionId = _questionId, Content = "x", Format = "PlainText"
            })))
            .Should().Be(ErrorCodes.COMMON_FORBIDDEN);
        (await ErrorOf(() => SendAsync(new DeleteMyEssayAnswerCommand { EssaySetId = _setId, QuestionId = _questionId })))
            .Should().Be(ErrorCodes.COMMON_FORBIDDEN);
    }

    [Test]
    public async Task Delete_OnlyAffectsOwnRow()
    {
        await SetUpPublicQuestionAsync();
        Guid other = await RunAsDefaultUserAsync(1);
        await AnswerAsync("của người khác");
        Guid me = await RunAsDefaultUserAsync();
        await AnswerAsync("của tôi");

        await SendAsync(new DeleteMyEssayAnswerCommand { EssaySetId = _setId, QuestionId = _questionId });

        (await FindAsync<UserQuestionSetHistory>(me, _questionId)).Should().BeNull();
        (await FindAsync<UserQuestionSetHistory>(other, _questionId)).Should().NotBeNull();
    }

    [Test]
    public async Task Answer_OnDeletedQuestion_NotFound()
    {
        await SetUpPublicQuestionAsync();
        await SendAsync(new DeleteEssayQuestionCommand { EssaySetId = _setId, QuestionId = _questionId });
        await RunAsDefaultUserAsync();

        (await ErrorOf(() => AnswerAsync())).Should().Be(ErrorCodes.ESSAY_QUESTION_NOT_FOUND);
    }
}
