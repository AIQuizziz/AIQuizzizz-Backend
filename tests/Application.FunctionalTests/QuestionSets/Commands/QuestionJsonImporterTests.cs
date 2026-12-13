using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.QuestionSets.QuestionJson;
using CleanArchitectureBase.Domain.Entities;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.QuestionSets.Commands;

public class QuestionJsonImporterTests : BaseTestFixture
{
    private const string ValidJson = """
        { "format": "aiquizzizz/questions", "version": 1,
          "questionSet": { "name": "Từ loại", "description": "mô tả", "tags": ["toeic"] },
          "questions": [
            { "type": "MultipleChoice", "content": "<b>noun</b> là?", "textFormat": "Html", "explanation": "gọi tên",
              "options": [ { "text": "danh từ", "correct": true }, { "text": "động từ" } ] },
            { "type": "Matching", "content": "Nối", "pairs": [ { "left": "decision", "right": "noun" }, { "left": "notify", "right": "verb" } ] }
          ] }
        """;

    private static async Task<QuestionJsonImportResult> ImportAsync(string json, Guid? folderId)
    {
        using IServiceScope scope = CreateScope();
        return await QuestionJsonImporter.ImportAsync(scope.ServiceProvider.GetRequiredService<ISender>(),
            scope.ServiceProvider.GetRequiredService<IFolderTestService>(), json, folderId, CancellationToken.None);
    }

    [Test]
    public async Task Import_CreatesPrivateOwnedSetInFolder()
    {
        Guid me = await RunAsDefaultUserAsync();
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "TOEIC" });

        QuestionJsonImportResult result = await ImportAsync(ValidJson, folderId);

        result.Errors.Should().BeEmpty();
        result.QuestionCount.Should().Be(2);
        QuestionSet? set = await FindAsync<QuestionSet>(result.QuestionSetId!.Value);
        set!.Name.Should().Be("Từ loại");
        set.VisibilityMode.Should().Be(QuestionSetVisibilityMode.Private);
        set.CreatedBy.Should().Be(me);

        List<Question> questions = await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == set.Id).OrderBy(x => x.Order));
        questions.Select(q => q.Type).Should().Equal(QuestionType.MultipleChoice, QuestionType.Matching);
        questions[0].TextFormat.Should().Be(TextFormat.Html);
        questions[0].ExplainText.Should().Be("gọi tên");

        (await QueryListAsync<QuestionSetUser>(q => q.Where(x => x.QuestionSetId == set.Id)))
            .Should().ContainSingle(u => u.UserId == me && u.ShareMode == QuestionSetUserShareMode.Owner);
        (await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.QuestionSetId == set.Id)))
            .Should().ContainSingle(f => f.FolderId == folderId);
    }

    [Test]
    public async Task Import_InvalidQuestion_CreatesNothing()
    {
        await RunAsDefaultUserAsync();
        string json = """
            { "questionSet": { "name": "Lỗi" },
              "questions": [ { "type": "MultipleChoice", "content": "không có đáp án đúng", "options": [ { "text": "a" }, { "text": "b" } ] } ] }
            """;

        QuestionJsonImportResult result = await ImportAsync(json, null);

        result.QuestionSetId.Should().BeNull();
        result.Errors.Should().ContainSingle().Which.Should().StartWith("Câu 1:");
        (await CountAsync<QuestionSet>()).Should().Be(0);
    }

    [Test]
    public async Task Import_IntoSomeoneElsesFolder_CreatesNothing()
    {
        await RunAsUserAsync("owner@local", "Testing1234!", Array.Empty<string>());
        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Của người khác" });
        await RunAsDefaultUserAsync();

        QuestionJsonImportResult result = await ImportAsync(ValidJson, folderId);

        result.QuestionSetId.Should().BeNull();
        result.Errors.Should().ContainSingle().Which.Should().Contain("không có quyền");
        (await CountAsync<QuestionSet>()).Should().Be(0);
    }
}
