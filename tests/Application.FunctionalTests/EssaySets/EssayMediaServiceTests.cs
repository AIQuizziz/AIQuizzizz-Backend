using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.EssaySets.Media;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

public class EssayMediaServiceTests : BaseTestFixture
{
    private static async Task<Guid> AddImageAsync(Guid ownerId, bool deleted = false,
        MediaModerationStatus status = MediaModerationStatus.Approved)
    {
        Guid id = Guid.NewGuid();
        await AddAsync(new Media
        {
            Id = id,
            OwnerId = ownerId,
            Type = MediaType.Image,
            ObjectKey = $"img/{id}.webp",
            ContentType = "image/webp",
            IsDeleted = deleted,
            ModerationStatus = status
        });
        return id;
    }

    private static async Task RunWithServiceAsync(Func<IEssayMediaService, Task> action)
    {
        using IServiceScope scope = CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<IEssayMediaService>());
    }

    [Test]
    public async Task EnsureAllowed_AcceptsOwnImage()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid image = await AddImageAsync(userId);

        await RunWithServiceAsync(s => s.EnsureAllowedAsync($"![](media:{image})", null, userId, CancellationToken.None));
    }

    [Test]
    public async Task EnsureAllowed_RejectsOthersImage()
    {
        Guid other = await RunAsDefaultUserAsync(1);
        Guid image = await AddImageAsync(other);
        Guid userId = await RunAsDefaultUserAsync();

        Func<Task> act = () => RunWithServiceAsync(s =>
            s.EnsureAllowedAsync($"![](media:{image})", null, userId, CancellationToken.None));

        (await act.Should().ThrowAsync<ErrorCodeException>()).Which.Errors.Should().ContainKey(ErrorCodes.ESSAY_MEDIA_NOT_ALLOWED);
    }

    [Test]
    public async Task EnsureAllowed_AcceptsOthersImageAlreadyInPreviousContent()
    {
        Guid other = await RunAsDefaultUserAsync(1);
        Guid image = await AddImageAsync(other);
        Guid userId = await RunAsDefaultUserAsync();
        string previous = $"old ![](media:{image})";

        await RunWithServiceAsync(s =>
            s.EnsureAllowedAsync($"new text ![](media:{image})", previous, userId, CancellationToken.None));
    }

    [Test]
    public async Task EnsureAllowed_RejectsViolatedOrDeleted()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid deleted = await AddImageAsync(userId, deleted: true);
        Guid violated = await AddImageAsync(userId, status: MediaModerationStatus.Violated);

        foreach (Guid image in new[] { deleted, violated })
        {
            Func<Task> act = () => RunWithServiceAsync(s =>
                s.EnsureAllowedAsync($"![](media:{image})", null, userId, CancellationToken.None));
            (await act.Should().ThrowAsync<ErrorCodeException>()).Which.Errors.Should().ContainKey(ErrorCodes.ESSAY_MEDIA_NOT_ALLOWED);
        }
    }

    [Test]
    public async Task BuildUrlMap_SkipsDeletedAndViolated()
    {
        Guid userId = await RunAsDefaultUserAsync();
        Guid ok = await AddImageAsync(userId);
        Guid deleted = await AddImageAsync(userId, deleted: true);
        Guid violated = await AddImageAsync(userId, status: MediaModerationStatus.Violated);
        string content = $"![](media:{ok}) ![](media:{deleted}) <img src=\"media:{violated}\">";

        Dictionary<Guid, string> map = new Dictionary<Guid, string>();
        await RunWithServiceAsync(async s => map = await s.BuildUrlMapAsync(new[] { content, null }, CancellationToken.None));

        map.Keys.Should().Equal(ok);
        map[ok].Should().Contain($"img/{ok}.webp");
    }
}
