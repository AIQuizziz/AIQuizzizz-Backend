using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Domain.Constants;

namespace CleanArchitectureBase.Application.Command.UnitTests.FolderTest;

using static Testing;

/// <summary>Danh sách thư mục theo cây (gốc theo góc nhìn người gọi, con của một thư mục, tìm mọi cấp), đường dẫn, chi tiết</summary>
public class NestedFolderListTests : BaseTestFixture
{
    private const string OwnerEmail = "owner-list@local";
    private const string MemberEmail = "member-list@local";

    private sealed record Tree(Guid OwnerId, Guid MemberId, Guid A, Guid B, Guid C);

    private static Task<Guid> AsOwnerAsync() => RunAsUserAsync(OwnerEmail, "Sa@1234", []);

    private static Task<Guid> AsMemberAsync() => RunAsUserAsync(MemberEmail, "Sa@1234", []);

    /// <summary>Chủ tạo A ⊃ B ⊃ C (tên tuỳ chọn), đang chạy dưới quyền chủ khi trả về</summary>
    private static async Task<Tree> BuildTreeAsync(string a = "A", string b = "B", string c = "C")
    {
        Guid memberId = await RunAsUserWithPlanAsync(email: MemberEmail);
        Guid ownerId = await RunAsUserWithPlanAsync(email: OwnerEmail);

        Guid idA = await SendAsync(new CreateFolderCommand { FolderName = a });
        Guid idB = await SendAsync(new CreateFolderCommand { FolderName = b, ParentId = idA });
        Guid idC = await SendAsync(new CreateFolderCommand { FolderName = c, ParentId = idB });
        return new Tree(ownerId, memberId, idA, idB, idC);
    }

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

    private static Task<SearchQuestionSetInFolderDto> OpenAsync(Guid folderId) =>
        SendAsync(new SearchQuestionSetInFolderQuery { FolderId = folderId });

    private static Task<PaginatedList<SearchFolderTestDto>> ListAsync(Guid? parentId = null, string? name = null,
        string? shareMode = null) =>
        SendAsync(new SearchFolderQuery
        {
            ParentId = parentId, FolderName = name, ShareMode = shareMode, PageNumber = 1, PageSize = 100
        });

    private static List<Guid> PathIds(List<FolderPathItemDto> path) => path.Select(p => p.Id).ToList();

    [Test]
    public async Task Roots_OnlyTopLevel()
    {
        Tree t = await BuildTreeAsync();

        PaginatedList<SearchFolderTestDto> roots = await ListAsync();
        roots.Items.Select(x => x.FolderTestId).Should().Equal(t.A);
        SearchFolderTestDto a = roots.Items.Single();
        a.HasChildren.Should().BeTrue();
        a.ParentId.Should().BeNull();
        a.ShareMode.Should().Be("Owner");
        a.CreateBy.Should().NotBeNullOrEmpty();
        PathIds(a.Path).Should().Equal(t.A);

        PaginatedList<SearchFolderTestDto> children = await ListAsync(parentId: t.A);
        SearchFolderTestDto b = children.Items.Should().ContainSingle().Subject;
        b.FolderTestId.Should().Be(t.B);
        b.ParentId.Should().Be(t.A);
        b.HasChildren.Should().BeTrue();
        PathIds(b.Path).Should().Equal(t.A, t.B);
        b.Path.Select(p => p.Name).Should().Equal("A", "B");

        PaginatedList<SearchFolderTestDto> grandChildren = await ListAsync(parentId: t.B);
        grandChildren.Items.Should().ContainSingle(x => x.FolderTestId == t.C && !x.HasChildren);
    }

    [Test]
    public async Task Children_HasChildrenIgnoresDeletedChild()
    {
        Tree t = await BuildTreeAsync();
        await SendAsync(new DeleteFolderCommand { FolderId = t.C });

        PaginatedList<SearchFolderTestDto> children = await ListAsync(parentId: t.A);
        children.Items.Should().ContainSingle(x => x.FolderTestId == t.B && !x.HasChildren);
        (await ListAsync(parentId: t.B)).Items.Should().BeEmpty();
    }

    [Test]
    public async Task Children_RequiresAccessToParent()
    {
        Tree t = await BuildTreeAsync();

        await AsMemberAsync();
        FluentAssertions.Specialized.ExceptionAssertions<ErrorCodeException> ex =
            await FluentActions.Invoking(() => ListAsync(parentId: t.A)).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);
    }

    [Test]
    public async Task Children_RequiresAccessToParent_NotJustToChild()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.B, t.MemberId, "Editable");

        await AsMemberAsync();
        await OpenAsync(t.B);
        FluentAssertions.Specialized.ExceptionAssertions<ErrorCodeException> ex =
            await FluentActions.Invoking(() => ListAsync(parentId: t.A)).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);

        (await ListAsync(parentId: t.B)).Items.Should().ContainSingle(x => x.FolderTestId == t.C && x.ParentId == t.B);
    }

    [Test]
    public async Task SharedChildOnly_AppearsAsRoot()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.B, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        (await ListAsync()).Items.Should().BeEmpty();

        await OpenAsync(t.B);

        SearchFolderTestDto b = (await ListAsync()).Items.Should().ContainSingle().Subject;
        b.FolderTestId.Should().Be(t.B);
        b.ShareMode.Should().Be("ViewOnly");
        PathIds(b.Path).Should().Equal(t.B);
        // Không lộ id của A (cha ngoài phần M thấy)
        b.ParentId.Should().BeNull();
    }

    [Test]
    public async Task UnviewedParentShare_ChildViewed()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");
        await ShareAsync(t.B, t.MemberId, "Editable");

        await AsMemberAsync();
        // Lần mở đầu tiên: đường dẫn đã tính theo IsViewed vừa đặt ở B, không đi lên A (chưa mở)
        PathIds((await OpenAsync(t.B)).Path).Should().Equal(t.B);

        SearchFolderTestDto b = (await ListAsync()).Items.Should().ContainSingle().Subject;
        b.FolderTestId.Should().Be(t.B);
        PathIds(b.Path).Should().Equal(t.B);
        b.ParentId.Should().BeNull();

        await OpenAsync(t.A);

        SearchFolderTestDto a = (await ListAsync()).Items.Should().ContainSingle().Subject;
        a.FolderTestId.Should().Be(t.A);
        PathIds(a.Path).Should().Equal(t.A);
        PathIds((await ListAsync(parentId: t.A)).Items.Single().Path).Should().Equal(t.A, t.B);
    }

    [Test]
    public async Task Path_StartsAtTopVisibleAncestor()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.B, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        // Dòng ở B chưa mở: đường dẫn vẫn bắt đầu từ B (tổ tiên xa nhất có dòng bất kỳ), không lộ A
        PathIds((await OpenAsync(t.C)).Path).Should().Equal(t.B, t.C);

        await OpenAsync(t.B);
        SearchQuestionSetInFolderDto detail = await OpenAsync(t.C);
        PathIds(detail.Path).Should().Equal(t.B, t.C);
        detail.Path.Select(p => p.Name).Should().Equal("B", "C");
    }

    [Test]
    public async Task Search_AllLevelsWithPath()
    {
        Tree t = await BuildTreeAsync("English", "IELTS", "Writing");
        Guid other = await SendAsync(new CreateFolderCommand { FolderName = "Writing Notes" });

        PaginatedList<SearchFolderTestDto> found = await ListAsync(name: "writ");
        found.Items.Select(x => x.FolderTestId).Should().Equal(t.C, other);
        SearchFolderTestDto c = found.Items.First();
        c.ParentId.Should().Be(t.B);
        PathIds(c.Path).Should().Equal(t.A, t.B, t.C);
        c.Path.Select(p => p.Name).Should().Equal("English", "IELTS", "Writing");

        // Thành viên được chia sẻ IELTS (đã mở): tìm thấy Writing, đường dẫn bắt đầu từ IELTS; không thấy thư mục khác của chủ
        await ShareAsync(t.B, t.MemberId, "ViewOnly");
        await AsMemberAsync();
        (await ListAsync(name: "writ")).Items.Should().BeEmpty();
        await OpenAsync(t.B);
        SearchFolderTestDto forMember = (await ListAsync(name: "writ")).Items.Should().ContainSingle().Subject;
        forMember.FolderTestId.Should().Be(t.C);
        PathIds(forMember.Path).Should().Equal(t.B, t.C);
        forMember.ParentId.Should().Be(t.B);

        // Kết quả là đỉnh đường dẫn của thành viên: không lộ id của English (cha ngoài phần thấy được)
        SearchFolderTestDto ielts = (await ListAsync(name: "ielts")).Items.Should().ContainSingle().Subject;
        ielts.FolderTestId.Should().Be(t.B);
        PathIds(ielts.Path).Should().Equal(t.B);
        ielts.ParentId.Should().BeNull();
    }

    [Test]
    public async Task Search_NoDuplicatesWhenSeveralListedAncestors()
    {
        Tree t = await BuildTreeAsync("English", "IELTS", "Writing");
        await ShareAsync(t.A, t.MemberId, "ViewOnly");
        await ShareAsync(t.B, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        await OpenAsync(t.A);
        await OpenAsync(t.B);

        PaginatedList<SearchFolderTestDto> found = await ListAsync(name: "t");
        found.Items.Select(x => x.FolderTestId).Should().Equal(t.B, t.C);
        found.TotalCount.Should().Be(2);
    }

    [Test]
    public async Task ShareModeFilter_UsesEffectiveMode()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.A, t.MemberId, "Editable");

        await AsMemberAsync();
        await OpenAsync(t.A);

        (await ListAsync(shareMode: "Editable")).Items.Select(x => x.FolderTestId).Should().Equal(t.A);
        (await ListAsync(shareMode: "ViewOnly")).Items.Should().BeEmpty();

        // Con không có dòng trực tiếp: lọc theo quyền hiệu lực kế thừa từ A
        (await ListAsync(parentId: t.A, shareMode: "Editable")).Items.Select(x => x.FolderTestId).Should().Equal(t.B);
        (await ListAsync(parentId: t.A, shareMode: "ViewOnly")).Items.Should().BeEmpty();
        (await ListAsync(name: "C", shareMode: "Editable")).Items.Select(x => x.FolderTestId).Should().Equal(t.C);
    }

    [Test]
    public async Task Detail_HasSubFoldersAndShareMode()
    {
        Tree t = await BuildTreeAsync();
        Guid b2 = await SendAsync(new CreateFolderCommand { FolderName = "Alpha", ParentId = t.A });
        Guid deleted = await SendAsync(new CreateFolderCommand { FolderName = "Gone", ParentId = t.A });
        await SendAsync(new DeleteFolderCommand { FolderId = deleted });

        SearchQuestionSetInFolderDto asOwner = await OpenAsync(t.A);
        asOwner.ShareMode.Should().Be("Owner");
        PathIds(asOwner.Path).Should().Equal(t.A);
        asOwner.SubFolders.Select(x => x.FolderTestId).Should().Equal(b2, t.B);
        SearchFolderTestDto b = asOwner.SubFolders.Single(x => x.FolderTestId == t.B);
        b.HasChildren.Should().BeTrue();
        b.ParentId.Should().Be(t.A);
        b.ShareMode.Should().Be("Owner");
        PathIds(b.Path).Should().Equal(t.A, t.B);
        asOwner.SubFolders.Single(x => x.FolderTestId == b2).HasChildren.Should().BeFalse();

        await ShareAsync(t.A, t.MemberId, "ViewOnly");
        await ShareAsync(t.B, t.MemberId, "Editable");
        await AsMemberAsync();
        SearchQuestionSetInFolderDto bDetail = await OpenAsync(t.B);
        bDetail.ShareMode.Should().Be("Editable");
        bDetail.SubFolders.Should().ContainSingle(x => x.FolderTestId == t.C && x.ShareMode == "Editable");

        SearchQuestionSetInFolderDto aDetail = await OpenAsync(t.A);
        aDetail.ShareMode.Should().Be("ViewOnly");
        aDetail.SubFolders.Single(x => x.FolderTestId == t.B).ShareMode.Should().Be("Editable");
    }
}
