using Microsoft.Extensions.DependencyInjection;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Command.UnitTests.FolderTest;

using static Testing;

/// <summary>Quyền hiệu lực (kế thừa từ tổ tiên), tạo thư mục con và luật tên giữa các thư mục anh em</summary>
public class NestedFolderPermissionTests : BaseTestFixture
{
    private static Task<Guid> RunAsOwnerAsync() => RunAsUserAsync("owner@local", "Owner1234!", []);

    private static Task<Guid> RunAsMemberAsync() => RunAsUserAsync("member@local", "Member1234!", []);

    private static async Task ShareAsync(Guid folderId, Guid userId, string mode)
    {
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = folderId,
            SharingModels = new List<UpsertSharingModelDto>
            {
                new() { SharingUserId = userId, ShareMode = mode }
            }
        });
    }

    private static async Task<FolderShareMode?> EffectiveModeAsync(Guid folderId, Guid userId)
    {
        using IServiceScope scope = CreateScope();
        IFolderTestService service = scope.ServiceProvider.GetRequiredService<IFolderTestService>();
        return await service.GetEffectiveShareModeAsync(folderId, userId, CancellationToken.None);
    }

    private static async Task<Guid?> TreeOwnerAsync(Guid folderId)
    {
        using IServiceScope scope = CreateScope();
        IFolderTestService service = scope.ServiceProvider.GetRequiredService<IFolderTestService>();
        return await service.GetTreeOwnerIdAsync(folderId, CancellationToken.None);
    }

    private static async Task ShouldFailWith(Func<Task> action, string errorCode)
    {
        FluentAssertions.Specialized.ExceptionAssertions<ErrorCodeException> ex =
            await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(errorCode);
    }

    [Test]
    public async Task CreateSubfolder_InheritsViewFromParentShare()
    {
        Guid memberId = await RunAsMemberAsync();
        await RunAsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });

        await ShareAsync(a, memberId, "ViewOnly");

        (await EffectiveModeAsync(b, memberId)).Should().Be(FolderShareMode.ViewOnly);
        (await QueryListAsync<FolderUser>(q => q.Where(x => x.FolderId == b))).Should().BeEmpty();
        (await QueryListAsync<Folder>(q => q.Where(x => x.Id == b))).Single().ParentId.Should().Be(a);
    }

    [Test]
    public async Task EffectiveMode_TakesHighest()
    {
        Guid memberId = await RunAsMemberAsync();
        await RunAsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        await ShareAsync(a, memberId, "ViewOnly");
        await ShareAsync(b, memberId, "Editable");

        (await EffectiveModeAsync(a, memberId)).Should().Be(FolderShareMode.ViewOnly);
        (await EffectiveModeAsync(b, memberId)).Should().Be(FolderShareMode.Editable);

        await RunAsMemberAsync();
        await SendAsync(new UpdateFolderCommand { FolderId = b, Name = "B mới" });
        (await QueryListAsync<Folder>(q => q.Where(x => x.Id == b))).Single().Name.Should().Be("B mới");

        await ShouldFailWith(() => SendAsync(new UpdateFolderCommand { FolderId = a, Name = "A mới" }),
            ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);
    }

    [Test]
    public async Task EditorCreatesSubfolder_OwnedByTreeOwner()
    {
        Guid memberId = await RunAsMemberAsync();
        Guid ownerId = await RunAsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        await ShareAsync(a, memberId, "Editable");

        await RunAsMemberAsync();
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = a });

        (await TreeOwnerAsync(c)).Should().Be(ownerId);
        (await QueryListAsync<FolderUser>(q => q.Where(x => x.FolderId == c))).Should().BeEmpty();
        (await EffectiveModeAsync(c, ownerId)).Should().Be(FolderShareMode.Owner);

        await RunAsOwnerAsync();
        await SendAsync(new UpdateSharingInFolderCommand { FolderId = a, DeleteUserIds = new List<Guid> { memberId } });

        (await EffectiveModeAsync(c, memberId)).Should().BeNull();
        await RunAsMemberAsync();
        await ShouldFailWith(() => SendAsync(new SearchQuestionSetInFolderQuery { FolderId = c }),
            ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);
    }

    [Test]
    public async Task ViewOnlyCannotCreateSubfolder()
    {
        Guid memberId = await RunAsMemberAsync();
        await RunAsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        await ShareAsync(a, memberId, "ViewOnly");

        await RunAsMemberAsync();
        await ShouldFailWith(() => SendAsync(new CreateFolderCommand { FolderName = "Con", ParentId = a }),
            ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);
        (await QueryListAsync<Folder>(q => q.Where(x => x.ParentId == a))).Should().BeEmpty();
    }

    [Test]
    public async Task CreateBeyondMaxLevel_Throws()
    {
        Guid ownerId = await RunAsOwnerAsync();

        // Chuỗi FolderTree.MaxLevel cấp: chain[0] là gốc (cấp 1), chain[i] là cấp i + 1
        List<Guid> chain = new();
        using (IServiceScope scope = CreateScope())
        {
            IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            Guid? parentId = null;
            for (int level = 1; level <= FolderTree.MaxLevel; level++)
            {
                Guid id = Guid.NewGuid();
                db.Folders.Add(new Folder { Id = id, Name = $"L{level}", ParentId = parentId });
                if (parentId is null)
                    db.FolderUsers.Add(new FolderUser { UserId = ownerId, FolderId = id, ShareMode = FolderShareMode.Owner });
                await FolderTree.AddLeafAsync(db, id, parentId, CancellationToken.None);
                await db.SaveChangesAsync(CancellationToken.None);
                chain.Add(id);
                parentId = id;
            }
        }

        Guid deepest = chain[FolderTree.MaxLevel - 1];
        await ShouldFailWith(() => SendAsync(new CreateFolderCommand { FolderName = "Quá sâu", ParentId = deepest }),
            ErrorCodes.FOLDER_TOO_DEEP);

        Guid level99 = chain[FolderTree.MaxLevel - 2];
        Guid created = await SendAsync(new CreateFolderCommand { FolderName = "Vừa đủ", ParentId = level99 });

        using IServiceScope check = CreateScope();
        IApplicationDbContext checkDb = check.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        (await FolderTree.GetLevelAsync(checkDb, created, CancellationToken.None)).Should().Be(FolderTree.MaxLevel);
    }

    [Test]
    public async Task SiblingNames()
    {
        await RunAsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B" });

        await SendAsync(new CreateFolderCommand { FolderName = "x", ParentId = a });
        await ShouldFailWith(() => SendAsync(new CreateFolderCommand { FolderName = " X ", ParentId = a }),
            ErrorCodes.FOLDER_ALREADY_EXISTS);

        // Cùng tên ở hai thư mục cha khác nhau được
        await SendAsync(new CreateFolderCommand { FolderName = "x", ParentId = b });
        // Con trùng tên một thư mục gốc được
        await SendAsync(new CreateFolderCommand { FolderName = "a", ParentId = b });
        // Gốc trùng tên một thư mục con được
        await SendAsync(new CreateFolderCommand { FolderName = "x" });

        // Đổi tên trùng anh em bị từ chối, đổi tên giữ nguyên chính nó thì được
        Guid y = await SendAsync(new CreateFolderCommand { FolderName = "y", ParentId = a });
        await ShouldFailWith(() => SendAsync(new UpdateFolderCommand { FolderId = y, Name = "X" }),
            ErrorCodes.FOLDER_ALREADY_EXISTS);
        await SendAsync(new UpdateFolderCommand { FolderId = y, Name = "Y" });

        // Gốc trùng tên gốc khác của cùng chủ vẫn bị từ chối
        await ShouldFailWith(() => SendAsync(new CreateFolderCommand { FolderName = "b" }),
            ErrorCodes.FOLDER_ALREADY_EXISTS);
        await ShouldFailWith(() => SendAsync(new UpdateFolderCommand { FolderId = a, Name = "B" }),
            ErrorCodes.FOLDER_ALREADY_EXISTS);
    }
}
