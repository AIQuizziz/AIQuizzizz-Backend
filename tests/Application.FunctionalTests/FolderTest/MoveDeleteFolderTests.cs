using Microsoft.Extensions.DependencyInjection;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.QuestionSets.Commands;
using CleanArchitectureBase.Application.QuestionSets.Dtos;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Command.UnitTests.FolderTest;

using static Testing;

/// <summary>Chuyển thư mục (cùng cả nhánh) sang cha khác hoặc ra gốc, và xoá thư mục cùng cả cây con</summary>
public class MoveDeleteFolderTests : BaseTestFixture
{
    private const string OwnerEmail = "owner-move@local";
    private const string MemberEmail = "member-move@local";
    private const string OtherEmail = "other-move@local";

    private static Task<Guid> AsOwnerAsync() => RunAsUserAsync(OwnerEmail, "Sa@1234", []);

    private static Task<Guid> AsMemberAsync() => RunAsUserAsync(MemberEmail, "Sa@1234", []);

    private static Task<Guid> AsOtherAsync() => RunAsUserAsync(OtherEmail, "Sa@1234", []);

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

    private static Task<Guid> MoveAsync(Guid folderId, Guid? parentId) =>
        SendAsync(new MoveFolderCommand { FolderId = folderId, ParentId = parentId });

    private static async Task<FolderShareMode?> EffectiveModeAsync(Guid folderId, Guid userId)
    {
        using IServiceScope scope = CreateScope();
        IFolderTestService service = scope.ServiceProvider.GetRequiredService<IFolderTestService>();
        return await service.GetEffectiveShareModeAsync(folderId, userId, CancellationToken.None);
    }

    private static async Task<List<(Guid AncestorId, int Depth)>> AncestorsAsync(Guid folderId)
    {
        List<FolderClosure> rows = await QueryListAsync<FolderClosure>(q => q.Where(c => c.DescendantId == folderId));
        return rows.Select(c => (c.AncestorId, c.Depth)).ToList();
    }

    private static async Task ShouldFailWith(Func<Task> action, string errorCode)
    {
        FluentAssertions.Specialized.ExceptionAssertions<ErrorCodeException> ex =
            await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(errorCode);
    }

    [Test]
    public async Task Move_UpdatesClosureAndInheritance()
    {
        Guid memberId = await AsMemberAsync();
        Guid otherId = await AsOtherAsync();
        await AsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B" });
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = a });
        Guid d = await SendAsync(new CreateFolderCommand { FolderName = "D", ParentId = c });
        await ShareAsync(a, memberId, "ViewOnly");
        (await EffectiveModeAsync(c, memberId)).Should().Be(FolderShareMode.ViewOnly);

        (await MoveAsync(c, b)).Should().Be(c);

        (await FindAsync<Folder>(c))!.ParentId.Should().Be(b);
        (await AncestorsAsync(c)).Should().BeEquivalentTo(new[] { (b, 1), (c, 0) });
        (await AncestorsAsync(d)).Should().BeEquivalentTo(new[] { (b, 2), (c, 1), (d, 0) });
        (await AncestorsAsync(a)).Should().BeEquivalentTo(new[] { (a, 0) });

        (await EffectiveModeAsync(c, memberId)).Should().BeNull();
        (await EffectiveModeAsync(d, memberId)).Should().BeNull();

        await ShareAsync(b, otherId, "ViewOnly");
        (await EffectiveModeAsync(c, otherId)).Should().Be(FolderShareMode.ViewOnly);
        (await EffectiveModeAsync(d, otherId)).Should().Be(FolderShareMode.ViewOnly);

        // Chuyển vào chính cha hiện tại: không đổi gì
        (await MoveAsync(c, b)).Should().Be(c);
        (await AncestorsAsync(d)).Should().BeEquivalentTo(new[] { (b, 2), (c, 1), (d, 0) });

        // Đưa D lên làm con của B (B vốn đã là tổ tiên): dòng (B, D) đổi độ sâu, không trùng khoá
        await MoveAsync(d, b);
        (await AncestorsAsync(d)).Should().BeEquivalentTo(new[] { (b, 1), (d, 0) });
        (await AncestorsAsync(c)).Should().BeEquivalentTo(new[] { (b, 1), (c, 0) });
    }

    [Test]
    public async Task Move_ValidatesIdsAndExistence()
    {
        await AsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid gone = await SendAsync(new CreateFolderCommand { FolderName = "Đã xoá" });
        await SendAsync(new DeleteFolderCommand { FolderId = gone });

        await ShouldFailWith(() => MoveAsync(Guid.Empty, a), ErrorCodes.COMMON_INVALID_MODEL);
        await ShouldFailWith(() => MoveAsync(Guid.NewGuid(), a), ErrorCodes.FOLDER_NOT_FOUND);
        await ShouldFailWith(() => MoveAsync(gone, a), ErrorCodes.FOLDER_NOT_FOUND);
        await ShouldFailWith(() => MoveAsync(a, Guid.NewGuid()), ErrorCodes.FOLDER_NOT_FOUND);
        await ShouldFailWith(() => MoveAsync(a, gone), ErrorCodes.FOLDER_NOT_FOUND);
    }

    [Test]
    public async Task Move_IntoOwnDescendant_Throws()
    {
        await AsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = b });

        await ShouldFailWith(() => MoveAsync(a, c), ErrorCodes.FOLDER_MOVE_INTO_ITSELF);
        await ShouldFailWith(() => MoveAsync(a, a), ErrorCodes.FOLDER_MOVE_INTO_ITSELF);
        await ShouldFailWith(() => MoveAsync(b, c), ErrorCodes.FOLDER_MOVE_INTO_ITSELF);

        (await AncestorsAsync(c)).Should().BeEquivalentTo(new[] { (a, 2), (b, 1), (c, 0) });
        (await FindAsync<Folder>(a))!.ParentId.Should().BeNull();
    }

    [Test]
    public async Task Move_TooDeep_Throws()
    {
        Guid ownerId = await AsOwnerAsync();

        // Chuỗi 98 cấp: chain[i] ở cấp i + 1
        List<Guid> chain = new();
        using (IServiceScope scope = CreateScope())
        {
            IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            Guid? parentId = null;
            for (int level = 1; level <= FolderTree.MaxLevel - 2; level++)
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

        // Nhánh cao 2: X ⊃ Y ⊃ Z
        Guid x = await SendAsync(new CreateFolderCommand { FolderName = "X" });
        Guid y = await SendAsync(new CreateFolderCommand { FolderName = "Y", ParentId = x });
        Guid z = await SendAsync(new CreateFolderCommand { FolderName = "Z", ParentId = y });

        Guid level98 = chain[97];
        await ShouldFailWith(() => MoveAsync(x, level98), ErrorCodes.FOLDER_TOO_DEEP);
        (await FindAsync<Folder>(x))!.ParentId.Should().BeNull();

        Guid level97 = chain[96];
        await MoveAsync(x, level97);

        using IServiceScope check = CreateScope();
        IApplicationDbContext checkDb = check.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        (await FolderTree.GetLevelAsync(checkDb, x, CancellationToken.None)).Should().Be(98);
        (await FolderTree.GetLevelAsync(checkDb, z, CancellationToken.None)).Should().Be(FolderTree.MaxLevel);
    }

    [Test]
    public async Task Move_RequiresOwnerOfBothTrees()
    {
        Guid memberId = await AsMemberAsync();
        Guid ownerId = await AsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B" });
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = a });
        await ShareAsync(a, memberId, "Editable");
        await ShareAsync(b, memberId, "Editable");

        // Editable ở cả hai cây vẫn không chuyển được
        await AsMemberAsync();
        await ShouldFailWith(() => MoveAsync(c, b), ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);
        await ShouldFailWith(() => MoveAsync(c, null), ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);

        // Chủ A có quyền Editable ở thư mục của người khác vẫn không chuyển C vào đó được
        Guid foreign = await SendAsync(new CreateFolderCommand { FolderName = "Của thành viên" });
        await ShareAsync(foreign, ownerId, "Editable");

        await AsOwnerAsync();
        await ShouldFailWith(() => MoveAsync(c, foreign), ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);

        (await FindAsync<Folder>(c))!.ParentId.Should().Be(a);
        (await AncestorsAsync(c)).Should().BeEquivalentTo(new[] { (a, 1), (c, 0) });
    }

    [Test]
    public async Task Move_RootIntoOtherAndBack_KeepsOwnerAndDirectShares()
    {
        Guid memberId = await AsMemberAsync();
        Guid ownerId = await AsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B" });
        await ShareAsync(a, memberId, "Editable");

        await MoveAsync(a, b);

        List<FolderUser> rowsInA = await QueryListAsync<FolderUser>(q => q.Where(x => x.FolderId == a));
        rowsInA.Should().NotContain(x => x.ShareMode == FolderShareMode.Owner);
        rowsInA.Should().ContainSingle(x => x.UserId == memberId && x.ShareMode == FolderShareMode.Editable);
        (await EffectiveModeAsync(a, ownerId)).Should().Be(FolderShareMode.Owner);
        (await EffectiveModeAsync(a, memberId)).Should().Be(FolderShareMode.Editable);

        await MoveAsync(a, null);

        (await FindAsync<Folder>(a))!.ParentId.Should().BeNull();
        (await AncestorsAsync(a)).Should().BeEquivalentTo(new[] { (a, 0) });
        rowsInA = await QueryListAsync<FolderUser>(q => q.Where(x => x.FolderId == a));
        rowsInA.Should().ContainSingle(x => x.UserId == ownerId && x.ShareMode == FolderShareMode.Owner);
        rowsInA.Should().ContainSingle(x => x.UserId == memberId && x.ShareMode == FolderShareMode.Editable);
        (await EffectiveModeAsync(a, ownerId)).Should().Be(FolderShareMode.Owner);
        (await EffectiveModeAsync(a, memberId)).Should().Be(FolderShareMode.Editable);
        (await EffectiveModeAsync(b, memberId)).Should().BeNull();
    }

    [Test]
    public async Task Move_SiblingNameConflict_Throws()
    {
        await AsOwnerAsync();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B" });
        await SendAsync(new CreateFolderCommand { FolderName = "x", ParentId = b });
        Guid xInA = await SendAsync(new CreateFolderCommand { FolderName = "X", ParentId = a });
        Guid aInB = await SendAsync(new CreateFolderCommand { FolderName = "a", ParentId = b });

        await ShouldFailWith(() => MoveAsync(xInA, b), ErrorCodes.FOLDER_ALREADY_EXISTS);
        // Ra gốc: trùng tên thư mục gốc A của cùng chủ
        await ShouldFailWith(() => MoveAsync(aInB, null), ErrorCodes.FOLDER_ALREADY_EXISTS);

        (await FindAsync<Folder>(xInA))!.ParentId.Should().Be(a);
        (await FindAsync<Folder>(aInB))!.ParentId.Should().Be(b);
    }

    [Test]
    public async Task Delete_SoftDeletesSubtreeKeepsSets()
    {
        await RunAsUserWithPlanAsync(email: OwnerEmail);
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = b });
        Guid other = await SendAsync(new CreateFolderCommand { FolderName = "Khác" });
        Guid setId = await SendAsync(new CreateQuestionSetCommand
        {
            Name = "Bộ trong C",
            Questions = new List<CreateUpdateQuestionDto>
            {
                new()
                {
                    Type = "MultipleChoice",
                    QuestionText = "Câu 1",
                    Score = 1,
                    MultipleChoices = new List<CreateMultipleChoiceDto>
                    {
                        new() { Text = "Đúng", IsAnswer = true },
                        new() { Text = "Sai", IsAnswer = false }
                    }
                }
            }
        });
        await SendAsync(new AddQuestionSetToFolderCommand { FolderId = c, QuestionSetId = setId });

        (await SendAsync(new DeleteFolderCommand { FolderId = a })).Should().Be(a);

        List<Folder> folders = await QueryListAsync<Folder>(q => q.Where(f => f.Id == a || f.Id == b || f.Id == c));
        folders.Should().HaveCount(3).And.OnlyContain(f => f.IsDeleted);
        (await FindAsync<Folder>(other))!.IsDeleted.Should().BeFalse();
        (await FindAsync<QuestionSet>(setId))!.IsDeleted.Should().BeFalse();
    }
}
