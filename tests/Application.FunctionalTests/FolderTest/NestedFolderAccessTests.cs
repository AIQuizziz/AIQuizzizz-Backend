using Microsoft.Extensions.DependencyInjection;
using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.QuestionSets.Commands;
using CleanArchitectureBase.Application.QuestionSets.Dtos;
using CleanArchitectureBase.Application.QuestionSets.Queries;
using CleanArchitectureBase.Application.Questions.Dtos;
using CleanArchitectureBase.Application.Reviews.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Command.UnitTests.FolderTest;

using static Testing;

/// <summary>Xem bộ, ảnh của câu, ôn tập theo quyền kế thừa trên cây thư mục; hộp chia sẻ có dòng kế thừa</summary>
public class NestedFolderAccessTests : BaseTestFixture
{
    private const string OwnerEmail = "owner-acc@local";
    private const string MemberEmail = "member-acc@local";

    private sealed record Tree(Guid OwnerId, Guid MemberId, Guid A, Guid B, Guid C, Guid SetId);

    private static Task<Guid> AsOwnerAsync() => RunAsUserAsync(OwnerEmail, "Sa@1234", []);

    private static Task<Guid> AsMemberAsync() => RunAsUserAsync(MemberEmail, "Sa@1234", []);

    private static CreateUpdateQuestionDto Question(string text, Guid? mediaId = null) => new()
    {
        Type = "MultipleChoice",
        QuestionText = text,
        Score = 1,
        MediaId = mediaId,
        MultipleChoices = new List<CreateMultipleChoiceDto>
        {
            new() { Text = "Đúng", IsAnswer = true },
            new() { Text = "Sai", IsAnswer = false }
        }
    };

    /// <summary>Chủ tạo A ⊃ B ⊃ C và một bộ riêng tư (2 câu) nằm trong C; mediaId gắn vào câu đầu nếu có</summary>
    private static async Task<Tree> BuildTreeAsync(Func<Guid, Task<Guid?>>? mediaFor = null)
    {
        Guid memberId = await RunAsUserWithPlanAsync(email: MemberEmail);
        Guid ownerId = await RunAsUserWithPlanAsync(email: OwnerEmail);
        Guid? mediaId = mediaFor is null ? null : await mediaFor(ownerId);

        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        Guid b = await SendAsync(new CreateFolderCommand { FolderName = "B", ParentId = a });
        Guid c = await SendAsync(new CreateFolderCommand { FolderName = "C", ParentId = b });
        Guid setId = await SendAsync(new CreateQuestionSetCommand
        {
            Name = "Bộ riêng tư",
            Questions = new List<CreateUpdateQuestionDto> { Question("Câu 1", mediaId), Question("Câu 2") }
        });
        await SendAsync(new AddQuestionSetToFolderCommand { FolderId = c, QuestionSetId = setId });

        return new Tree(ownerId, memberId, a, b, c, setId);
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

    private static async Task<FolderShareMode?> EffectiveModeAsync(Guid folderId, Guid userId)
    {
        using IServiceScope scope = CreateScope();
        IFolderTestService service = scope.ServiceProvider.GetRequiredService<IFolderTestService>();
        return await service.GetEffectiveShareModeAsync(folderId, userId, CancellationToken.None);
    }

    private static async Task ShouldFailWith(Func<Task> action, string errorCode)
    {
        FluentAssertions.Specialized.ExceptionAssertions<ErrorCodeException> ex =
            await FluentActions.Invoking(action).Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(errorCode);
    }

    private static Task<List<QuestionResponseDto>> ViewSetAsync(Guid setId) =>
        SendAsync(new GetQuestionSetQuestionsQuery { QuestionSetId = setId });

    [Test]
    public async Task ParentShare_GrantsViewOfPrivateSetInGrandchild()
    {
        Tree t = await BuildTreeAsync();

        await AsMemberAsync();
        await ShouldFailWith(() => ViewSetAsync(t.SetId), ErrorCodes.COMMON_FORBIDDEN);

        await AsOwnerAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        (await ViewSetAsync(t.SetId)).Should().HaveCount(2);
    }

    [Test]
    public async Task ParentShare_ListsSetsInGrandchild_AndMarksOnlyDirectRowViewed()
    {
        Tree t = await BuildTreeAsync();

        await AsMemberAsync();
        await ShouldFailWith(() => SendAsync(new SearchQuestionSetInFolderQuery { FolderId = t.C }),
            ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);

        await AsOwnerAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");
        await ShareAsync(t.B, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        SearchQuestionSetInFolderDto inC = await SendAsync(new SearchQuestionSetInFolderQuery { FolderId = t.C });
        inC.FolderName.Should().Be("C");
        inC.QuestionSets.Items.Should().ContainSingle(x => x.QuestionSetId == t.SetId);

        // Mở C (không có dòng trực tiếp) không đụng dòng ở tổ tiên
        List<FolderUser> rows = await QueryListAsync<FolderUser>(q => q.Where(x => x.UserId == t.MemberId));
        rows.Should().OnlyContain(x => !x.IsViewed);

        // Mở B chỉ đặt IsViewed cho dòng trực tiếp ở B
        await SendAsync(new SearchQuestionSetInFolderQuery { FolderId = t.B });
        rows = await QueryListAsync<FolderUser>(q => q.Where(x => x.UserId == t.MemberId));
        rows.Single(x => x.FolderId == t.B).IsViewed.Should().BeTrue();
        rows.Single(x => x.FolderId == t.A).IsViewed.Should().BeFalse();
    }

    [Test]
    public async Task ParentShare_GrantsMediaOfQuestionInGrandchild()
    {
        Guid mediaId = Guid.NewGuid();
        Tree t = await BuildTreeAsync(async ownerId =>
        {
            await AddAsync(new Media
            {
                Id = mediaId, OwnerId = ownerId, Type = MediaType.Image, ObjectKey = $"img/{mediaId}.webp",
                ContentType = "image/webp", Size = 999, ModerationStatus = MediaModerationStatus.Approved
            });
            return mediaId;
        });

        // Thành viên dùng lại ảnh của câu trong bộ (đường kiểm QuestionMediaExtensions khi copy câu hỏi)
        CreateQuestionSetCommand copy = new CreateQuestionSetCommand
        {
            Name = "Bản sao",
            Questions = new List<CreateUpdateQuestionDto> { Question("Câu có ảnh", mediaId) }
        };

        await AsMemberAsync();
        await ShouldFailWith(() => SendAsync(copy), ErrorCodes.MEDIA_NOT_FOUND);

        await AsOwnerAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        Guid copyId = await SendAsync(copy);
        (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == copyId)))
            .Should().ContainSingle().Which.MediaId.Should().Be(mediaId);
    }

    [Test]
    public async Task ParentShare_AllowsReviewOfGrandchildSet()
    {
        Tree t = await BuildTreeAsync();

        await AsMemberAsync();
        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = t.SetId }),
            ErrorCodes.COMMON_FORBIDDEN);

        await AsOwnerAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        ReviewSessionDto session = await SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = t.SetId });
        session.Cards.Should().HaveCount(2);
    }

    [Test]
    public async Task DeletedSubtree_RevokesAccess()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        (await ViewSetAsync(t.SetId)).Should().HaveCount(2);

        // Xoá A là xoá cả B, C
        await AsOwnerAsync();
        await SendAsync(new DeleteFolderCommand { FolderId = t.A });

        await AsMemberAsync();
        await ShouldFailWith(() => ViewSetAsync(t.SetId), ErrorCodes.COMMON_FORBIDDEN);
        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = t.SetId }),
            ErrorCodes.COMMON_FORBIDDEN);
    }

    [Test]
    public async Task ShareOnDeletedAncestor_GrantsNothing()
    {
        Tree t = await BuildTreeAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");

        await AsMemberAsync();
        (await ViewSetAsync(t.SetId)).Should().HaveCount(2);

        // Chỉ A bị đánh dấu xoá (dữ liệu lệch: B, C còn sống): dòng chia sẻ ở A không còn cho quyền gì
        Folder folderA = (await FindAsync<Folder>(t.A))!;
        folderA.IsDeleted = true;
        await UpdateAsync(folderA);

        (await EffectiveModeAsync(t.C, t.MemberId)).Should().BeNull();
        (await EffectiveModeAsync(t.C, t.OwnerId)).Should().BeNull();
        await ShouldFailWith(() => SendAsync(new SearchQuestionSetInFolderQuery { FolderId = t.C }),
            ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER);
        await ShouldFailWith(() => ViewSetAsync(t.SetId), ErrorCodes.COMMON_FORBIDDEN);
        await ShouldFailWith(() => SendAsync(new GetReviewSessionQuery { Scope = "Set", Id = t.SetId }),
            ErrorCodes.COMMON_FORBIDDEN);
    }

    [Test]
    public async Task Sharing_ShowsInheritedRows()
    {
        Tree t = await BuildTreeAsync();
        Guid both = await RunAsUserAsync("both-acc@local", "Sa@1234", []);
        Guid higher = await RunAsUserAsync("higher-acc@local", "Sa@1234", []);

        await AsOwnerAsync();
        await ShareAsync(t.A, t.MemberId, "ViewOnly");
        // Cùng mức ở A và B: dòng trực tiếp thắng
        await ShareAsync(t.A, both, "ViewOnly");
        await ShareAsync(t.B, both, "ViewOnly");
        // Editable ở A cao hơn ViewOnly trực tiếp ở B: lấy quyền cao hơn và nguồn của nó
        await ShareAsync(t.A, higher, "Editable");
        await ShareAsync(t.B, higher, "ViewOnly");

        ResourceShareDto sharing = await SendAsync(new GetSharingInFolderQuery { FolderId = t.B });

        sharing.SharingModel.Should().HaveCount(4);
        sharing.SharingModel.Select(x => x.UserId).Should().OnlyHaveUniqueItems();

        SharingModelDto owner = sharing.SharingModel.Single(x => x.UserId == t.OwnerId);
        owner.ShareMode.Should().Be("Owner");
        owner.InheritedFromFolderId.Should().Be(t.A);
        owner.InheritedFromFolderName.Should().Be("A");

        SharingModelDto member = sharing.SharingModel.Single(x => x.UserId == t.MemberId);
        member.ShareMode.Should().Be("ViewOnly");
        member.InheritedFromFolderId.Should().Be(t.A);
        member.InheritedFromFolderName.Should().Be("A");

        SharingModelDto direct = sharing.SharingModel.Single(x => x.UserId == both);
        direct.ShareMode.Should().Be("ViewOnly");
        direct.InheritedFromFolderId.Should().BeNull();
        direct.InheritedFromFolderName.Should().BeNull();

        SharingModelDto inherited = sharing.SharingModel.Single(x => x.UserId == higher);
        inherited.ShareMode.Should().Be("Editable");
        inherited.InheritedFromFolderName.Should().Be("A");

        sharing.SharingModel[0].UserId.Should().Be(t.OwnerId);
        sharing.SharingModel[1].UserId.Should().Be(higher);

        // Kế thừa từ nhiều tổ tiên cùng mức: lấy nguồn gần nhất (B gần C hơn A)
        ResourceShareDto inC = await SendAsync(new GetSharingInFolderQuery { FolderId = t.C });
        inC.SharingModel.Single(x => x.UserId == both).InheritedFromFolderName.Should().Be("B");
    }

    [Test]
    public async Task Sharing_InheritedRowNotLeakedAboveCaller()
    {
        Tree t = await BuildTreeAsync();
        Guid x = await RunAsUserAsync("x-acc@local", "Sa@1234", []);

        await AsOwnerAsync();
        await ShareAsync(t.B, t.MemberId, "Editable");
        await ShareAsync(t.A, x, "ViewOnly");

        await AsMemberAsync();
        ResourceShareDto sharing = await SendAsync(new GetSharingInFolderQuery { FolderId = t.C });

        SharingModelDto xRow = sharing.SharingModel.Single(s => s.UserId == x);
        xRow.ShareMode.Should().Be("ViewOnly");
        xRow.InheritedFromFolderId.Should().Be(t.B);
        xRow.InheritedFromFolderName.Should().Be("B");

        SharingModelDto owner = sharing.SharingModel.Single(s => s.UserId == t.OwnerId);
        owner.ShareMode.Should().Be("Owner");
        owner.InheritedFromFolderName.Should().Be("B");

        sharing.SharingModel.Single(s => s.UserId == t.MemberId).InheritedFromFolderName.Should().Be("B");
        sharing.SharingModel.Should().NotContain(s => s.InheritedFromFolderId == t.A || s.InheritedFromFolderName == "A");
    }

    [Test]
    public async Task UpdateSharing_ProtectsTreeOwner()
    {
        Tree t = await BuildTreeAsync();
        Guid editorId = await RunAsUserAsync("editor-acc@local", "Sa@1234", []);
        await AsOwnerAsync();
        await ShareAsync(t.A, editorId, "Editable");

        // Thư mục do người Editable tạo: CreatedBy là người đó, chủ cây vẫn là chủ A
        await RunAsUserAsync("editor-acc@local", "Sa@1234", []);
        Guid d = await SendAsync(new CreateFolderCommand { FolderName = "D", ParentId = t.A });

        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = d,
            SharingModels = new List<UpsertSharingModelDto>
            {
                new() { SharingUserId = t.OwnerId, ShareMode = "ViewOnly" }
            },
            DeleteUserIds = new List<Guid> { t.OwnerId }
        });
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = t.B,
            DeleteUserIds = new List<Guid> { t.OwnerId }
        });

        (await QueryListAsync<FolderUser>(q => q.Where(x => x.UserId == t.OwnerId && x.FolderId == d)))
            .Should().BeEmpty();
        (await EffectiveModeAsync(d, t.OwnerId)).Should().Be(FolderShareMode.Owner);
        (await EffectiveModeAsync(t.B, t.OwnerId)).Should().Be(FolderShareMode.Owner);
    }
}
