using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.EssaySets.Commands;
using CleanArchitectureBase.Application.MediaFiles.Services;
using CleanArchitectureBase.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

public class EssayModerationTests : BaseTestFixture
{
    /// <summary>Ảnh "đã upload" mà FakeMediaAiClient sẽ coi là vi phạm (tên file bắt đầu bằng "violate")</summary>
    private static async Task<Guid> AddViolatingImageAsync(Guid ownerId)
    {
        Guid id = Guid.NewGuid();
        using IServiceScope scope = CreateScope();
        IMediaAiClient client = scope.ServiceProvider.GetRequiredService<IMediaAiClient>();
        MediaProcessResult processed = await client.ProcessAsync(Stream.Null, "violate.png", "image/png", id, "image",
            CancellationToken.None);
        await AddAsync(new Media
        {
            Id = id, OwnerId = ownerId, Type = MediaType.Image, ObjectKey = processed.ObjectKey,
            ContentType = processed.ContentType, OriginalFileName = "violate.png",
            ModerationStatus = MediaModerationStatus.Pending
        });
        return id;
    }

    [Test]
    public async Task Violation_StripsImageFromEssayQuestionAndAnswer_KeepsThem()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid image = await AddViolatingImageAsync(userId);
        Guid setId = await SendAsync(new CreateEssaySetCommand { Name = "Set", VisibilityMode = QuestionSetVisibilityMode.Public });
        Guid questionId = await SendAsync(new CreateEssayQuestionCommand
        {
            EssaySetId = setId, Content = $"Đề ![](media:{image}) hết", Format = "Markdown"
        });
        await SendAsync(new CreateMyEssayAnswerCommand
        {
            EssaySetId = setId, QuestionId = questionId, Content = $"<p>Bài<img src=\"media:{image}\"></p>", Format = "Html"
        });

        using (IServiceScope scope = CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IModerationService>().ModerateImageAsync(image);
        }

        Question? question = await FindAsync<Question>(questionId);
        question!.IsDeleted.Should().BeFalse();
        question.QuestionText.Should().Be("Đề  hết");
        UserQuestionSetHistory? answer = await FindAsync<UserQuestionSetHistory>(userId, questionId);
        answer.Should().NotBeNull();
        answer!.AnswerText.Should().Be("<p>Bài</p>");
        answer.AnswerEditedAt.Should().BeNull();
        (await QueryListAsync<UserViolation>(q => q.Where(v => v.UserId == userId && v.MediaId == image))).Should().HaveCount(1);
        (await FindAsync<Media>(image))!.ModerationStatus.Should().Be(MediaModerationStatus.Violated);
    }
}
