using Microsoft.Extensions.DependencyInjection;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Command.UnitTests.FolderTest;

using static Testing;

/// <summary>Cây thư mục: cột ParentId và bảng closure FolderClosures</summary>
public class FolderTreeTests : BaseTestFixture
{
    private static async Task<Guid> AddFolderAsync(string name, Guid? parentId)
    {
        Guid id = Guid.NewGuid();
        using IServiceScope scope = CreateScope();
        IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        db.Folders.Add(new Folder { Id = id, Name = name, ParentId = parentId });
        await FolderTree.AddLeafAsync(db, id, parentId, CancellationToken.None);
        await db.SaveChangesAsync(CancellationToken.None);
        return id;
    }

    [Test]
    public async Task CreateRootFolder_HasSelfRow()
    {
        await RunAsUserWithPlanAsync();

        Guid folderId = await SendAsync(new CreateFolderCommand { FolderName = "Gốc" });

        List<FolderClosure> rows = await QueryListAsync<FolderClosure>(q =>
            q.Where(c => c.DescendantId == folderId));
        rows.Should().ContainSingle();
        rows[0].AncestorId.Should().Be(folderId);
        rows[0].Depth.Should().Be(0);
    }

    [Test]
    public async Task AddLeaf_BuildsAncestorRows()
    {
        await RunAsUserWithPlanAsync();

        Guid a = await AddFolderAsync("A", null);
        Guid b = await AddFolderAsync("B", a);
        Guid c = await AddFolderAsync("C", b);

        List<FolderClosure> rows = await QueryListAsync<FolderClosure>(q =>
            q.Where(x => x.DescendantId == c));
        rows.Select(x => (x.AncestorId, x.Depth)).Should().BeEquivalentTo(new[]
        {
            (a, 2),
            (b, 1),
            (c, 0)
        });

        using IServiceScope scope = CreateScope();
        IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        (await FolderTree.GetLevelAsync(db, c, CancellationToken.None)).Should().Be(3);
        (await FolderTree.GetLevelAsync(db, a, CancellationToken.None)).Should().Be(1);
        (await FolderTree.GetHeightAsync(db, a, CancellationToken.None)).Should().Be(2);
        (await FolderTree.GetHeightAsync(db, c, CancellationToken.None)).Should().Be(0);
        (await FolderTree.GetSubtreeIdsAsync(db, b, CancellationToken.None)).Should().BeEquivalentTo(new[] { b, c });
    }
}
