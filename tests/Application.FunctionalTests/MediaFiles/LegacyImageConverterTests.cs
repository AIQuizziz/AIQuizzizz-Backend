using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.MediaFiles.Commands;
using CleanArchitectureBase.Application.MediaFiles.Dtos;
using CleanArchitectureBase.Application.MediaFiles.Services;
using CleanArchitectureBase.Domain.Entities;
using CleanArchitectureBase.Application.Command.UnitTests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.MediaFiles;

public class LegacyImageConverterTests : BaseTestFixture
{
    private static async Task<Guid> AddMediaAsync(Guid ownerId, MediaType type, string objectKey, string contentType,
        bool deleted = false)
    {
        Guid id = Guid.NewGuid();
        await AddAsync(new Media
        {
            Id = id, OwnerId = ownerId, Type = type, ObjectKey = objectKey.Replace("{id}", id.ToString()),
            ContentType = contentType, Size = 999, ModerationStatus = MediaModerationStatus.Approved, IsDeleted = deleted
        });
        return id;
    }

    private static async Task<int> ConvertAllAsync()
    {
        using IServiceScope scope = CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ILegacyImageConverter>().ConvertAllAsync(CancellationToken.None);
    }

    private static FakeMediaAiClient MediaAi()
    {
        using IServiceScope scope = CreateScope();
        return (FakeMediaAiClient)scope.ServiceProvider.GetRequiredService<IMediaAiClient>();
    }

    [Test]
    public async Task ConvertAll_UpdatesJpegRowsOnly_AndIsIdempotent()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid jpg1 = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        Guid jpg2 = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        Guid webp = await AddMediaAsync(userId, MediaType.Image, "img/{id}.webp", "image/webp");
        Guid video = await AddMediaAsync(userId, MediaType.Video, "vid/{id}.mp4", "video/mp4");

        (await ConvertAllAsync()).Should().Be(2);

        foreach (Guid id in new[] { jpg1, jpg2, webp })
        {
            Media? media = await FindAsync<Media>(id);
            media!.ObjectKey.Should().Be($"img/{id}.webp");
            media.ContentType.Should().Be("image/webp");
        }
        (await FindAsync<Media>(jpg1))!.Size.Should().Be(1234);
        (await FindAsync<Media>(video))!.ObjectKey.Should().Be($"vid/{video}.mp4");
        (await ConvertAllAsync()).Should().Be(0);
    }

    [Test]
    public async Task Cleanup_RefusesWhileJpegRowsRemain()
    {
        Guid userId = await RunAsDefaultUserAsync();
        await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        await RunAsAdministratorAsync();

        await FluentActions.Invoking(() => SendAsync(new CleanupLegacyJpegCommand())).Should().ThrowAsync<ErrorCodeException>();
    }

    [Test]
    public async Task Cleanup_DeletesJpegKeysAfterConversion()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid image = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        await ConvertAllAsync();
        await RunAsAdministratorAsync();

        int sent = await SendAsync(new CleanupLegacyJpegCommand());

        sent.Should().BeGreaterThanOrEqualTo(1);
        MediaAi().DeletedKeys.Should().Contain($"img/{image}.jpg");
    }

    [Test]
    public async Task Cleanup_RequiresAdministrator()
    {
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => SendAsync(new CleanupLegacyJpegCommand())).Should().ThrowAsync<Exception>();
    }

    [Test]
    public async Task DeletedMedia_IsSkipped_AndDoesNotBlockCleanup()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid deleted = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg", deleted: true);

        (await ConvertAllAsync()).Should().Be(0);
        (await FindAsync<Media>(deleted))!.ObjectKey.Should().Be($"img/{deleted}.jpg");

        await RunAsAdministratorAsync();
        await SendAsync(new CleanupLegacyJpegCommand());
    }

    private static async Task<int> LoadLegacyAsync()
    {
        using IServiceScope scope = CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ILegacyImageConverter>().LoadLegacyKeysAsync(CancellationToken.None);
    }

    [Test]
    public async Task LegacyImage_IsSignedAsJpegUntilConverted()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid legacy = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        Guid fresh = await AddMediaAsync(userId, MediaType.Image, "img/{id}.webp", "image/webp");

        (await LoadLegacyAsync()).Should().Be(1);
        QuestionMediaDto.From(legacy, MediaType.Image)!.Url.Should().Contain($"img/{legacy}.jpg");
        QuestionMediaDto.From(fresh, MediaType.Image)!.Url.Should().Contain($"img/{fresh}.webp");

        await ConvertAllAsync();

        QuestionMediaDto.From(legacy, MediaType.Image)!.Url.Should().Contain($"img/{legacy}.webp");
    }

    [Test]
    public async Task TransientFailure_ConvertsOthers_ThenThrowsForRetry()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid ok = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        Guid down = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        await LoadLegacyAsync();
        MediaAi().ConvertFailures[down] = new HttpRequestException("media-ai not ready");
        try
        {
            await FluentActions.Invoking(ConvertAllAsync).Should().ThrowAsync<Exception>();
        }
        finally
        {
            MediaAi().ConvertFailures.TryRemove(down, out _);
        }

        (await FindAsync<Media>(ok))!.ObjectKey.Should().Be($"img/{ok}.webp");
        (await FindAsync<Media>(down))!.ObjectKey.Should().Be($"img/{down}.jpg");
        QuestionMediaDto.From(down, MediaType.Image)!.Url.Should().Contain($"img/{down}.jpg");
        (await ConvertAllAsync()).Should().Be(1);
    }

    [Test]
    public async Task MissingJpeg_IsSkippedWithoutThrowing()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid missing = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        Guid ok = await AddMediaAsync(userId, MediaType.Image, "img/{id}.jpg", "image/jpeg");
        MediaAi().ConvertFailures[missing] = new MediaAiException("MEDIA_NOT_FOUND", 404, "Object not found");
        try
        {
            (await ConvertAllAsync()).Should().Be(1);
        }
        finally
        {
            MediaAi().ConvertFailures.TryRemove(missing, out _);
        }
        (await FindAsync<Media>(ok))!.ObjectKey.Should().Be($"img/{ok}.webp");
    }
}
