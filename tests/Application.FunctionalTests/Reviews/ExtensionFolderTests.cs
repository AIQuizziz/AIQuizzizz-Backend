using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Extension;
using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.QuestionSets.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.Reviews;

public class ExtensionFolderTests : BaseTestFixture
{
    // 05:00Z = 12:00 ngày 11/12 giờ VN
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 11, 5, 0, 0, TimeSpan.Zero);

    private static Task<CaptureFlashcardResult> Capture(string front)
    {
        return SendAsync(new CaptureFlashcardCommand { Front = front, Translate = false });
    }

    private static async Task<List<FolderQuestionSet>> ExtensionFolderLinks(Guid userId)
    {
        List<Guid> folderIds = (await QueryListAsync<FolderUser>(q => q.Where(fu => fu.UserId == userId
                && fu.ShareMode == FolderShareMode.Owner && fu.Folder!.Name == ExtensionFolder.Name)))
            .Select(fu => fu.FolderId).ToList();
        folderIds.Should().HaveCountLessThanOrEqualTo(1);
        return await QueryListAsync<FolderQuestionSet>(q => q.Where(x => folderIds.Contains(x.FolderId)));
    }

    private static async Task AddSettings(Guid userId, ExtensionTargetMode mode, Guid? targetSetId = null)
    {
        await AddAsync(new ExtensionSetting
        {
            UserId = userId, TargetMode = mode, TargetQuestionSetId = targetSetId, TimeZone = "Asia/Ho_Chi_Minh",
            TranslateEnabled = false
        });
    }

    [Test]
    public async Task Capture_NewPeriodSet_AddsToExtensionFolder()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        await AddSettings(me, ExtensionTargetMode.Daily);

        CaptureFlashcardResult result = await Capture("cat");

        result.QuestionSetName.Should().Be("Flashcards 2026-12-11");
        (await ExtensionFolderLinks(me)).Should().ContainSingle().Which.QuestionSetId.Should().Be(result.QuestionSetId);
    }

    [Test]
    public async Task Capture_SecondCardSameDay_DoesNotDuplicate()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        await AddSettings(me, ExtensionTargetMode.Daily);

        await Capture("cat");
        await Capture("dog");
        SetUtcNow(Now.AddDays(1));
        await Capture("bird");

        List<FolderQuestionSet> links = await ExtensionFolderLinks(me);
        links.Should().HaveCount(2);
        (await QueryListAsync<FolderUser>(q => q.Where(fu => fu.UserId == me))).Should().ContainSingle();
    }

    [Test]
    public async Task Capture_FixedMode_NoFolder()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        QuestionSet target = await ReviewTestData.CreateSetAsync(me, 0);
        await AddSettings(me, ExtensionTargetMode.Fixed, target.Id);

        await Capture("cat");

        (await QueryListAsync<FolderUser>(q => q.Where(fu => fu.UserId == me))).Should().BeEmpty();
    }

    [Test]
    public async Task Capture_NewFolder_HasClosureSelfRow()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        await AddSettings(me, ExtensionTargetMode.Daily);

        await Capture("cat");

        Folder folder = (await QueryListAsync<Folder>(q => q.Where(x => x.Name == ExtensionFolder.Name))).Single();
        folder.ParentId.Should().BeNull();
        FolderClosure self = (await QueryListAsync<FolderClosure>(q => q.Where(c => c.DescendantId == folder.Id))).Single();
        self.AncestorId.Should().Be(folder.Id);
        self.Depth.Should().Be(0);
    }

    [Test]
    public async Task ExtensionFolder_FoundAfterMovedIntoSubfolder()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        await AddSettings(me, ExtensionTargetMode.Daily);
        CaptureFlashcardResult first = await Capture("cat");
        Folder extension = (await QueryListAsync<Folder>(q => q.Where(x => x.Name == ExtensionFolder.Name))).Single();
        Guid a = await SendAsync(new CreateFolderCommand { FolderName = "A" });
        await SendAsync(new MoveFolderCommand { FolderId = extension.Id, ParentId = a });

        SetUtcNow(Now.AddDays(1));
        CaptureFlashcardResult second = await Capture("dog");

        second.QuestionSetId.Should().NotBe(first.QuestionSetId);
        List<Folder> folders = await QueryListAsync<Folder>(q => q.Where(x => x.Name == ExtensionFolder.Name));
        folders.Should().ContainSingle().Which.Id.Should().Be(extension.Id);
        (await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.FolderId == extension.Id)))
            .Select(x => x.QuestionSetId).Should().BeEquivalentTo(new[] { first.QuestionSetId, second.QuestionSetId });
    }

    [Test]
    public async Task Capture_EditableSharee_CannotRedirectCapturesIntoTheirSubfolder()
    {
        SetUtcNow(Now);
        Guid sharee = await RunAsUserAsync("ext-sharee@local", "Sa@1234", []);
        Guid owner = await RunAsDefaultUserAsync();
        await AddSettings(owner, ExtensionTargetMode.Daily);
        Guid root = await SendAsync(new CreateFolderCommand { FolderName = "Chung" });
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = root,
            SharingModels = new List<UpsertSharingModelDto>
            {
                new() { SharingUserId = sharee, ShareMode = "Editable" }
            }
        });

        // Người được chia sẻ tạo thư mục con trùng tên trong cây của chủ (thư mục con thuộc chủ cây)
        await RunAsUserAsync("ext-sharee@local", "Sa@1234", []);
        Guid shareeFolder = await SendAsync(new CreateFolderCommand { FolderName = ExtensionFolder.Name, ParentId = root });

        await RunAsDefaultUserAsync();
        CaptureFlashcardResult result = await Capture("cat");

        (await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.FolderId == shareeFolder))).Should().BeEmpty();
        List<FolderQuestionSet> links = await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.QuestionSetId == result.QuestionSetId));
        links.Should().ContainSingle().Which.FolderId.Should().NotBe(shareeFolder);
        Folder landed = (await QueryListAsync<Folder>(q => q.Where(x => x.Id == links[0].FolderId))).Single();
        landed.ParentId.Should().BeNull();
        landed.CreatedBy.Should().Be(owner);

        await RunAsUserAsync("ext-sharee@local", "Sa@1234", []);
        FluentAssertions.Specialized.ExceptionAssertions<ErrorCodeException> ex = await FluentActions
            .Invoking(() => SendAsync(new GetQuestionSetQuestionsQuery { QuestionSetId = result.QuestionSetId }))
            .Should().ThrowAsync<ErrorCodeException>();
        ex.Which.Errors.Should().ContainKey(ErrorCodes.COMMON_FORBIDDEN);
    }

    [Test]
    public async Task Capture_EditableSharee_CannotRenameOwnerFolderIntoExtensionFolder()
    {
        SetUtcNow(Now);
        Guid sharee = await RunAsUserAsync("ext-sharee2@local", "Sa@1234", []);
        Guid owner = await RunAsDefaultUserAsync();
        await AddSettings(owner, ExtensionTargetMode.Daily);
        Guid root = await SendAsync(new CreateFolderCommand { FolderName = "Chung" });
        Guid ownerChild = await SendAsync(new CreateFolderCommand { FolderName = "Ghi chú", ParentId = root });
        await SendAsync(new UpdateSharingInFolderCommand
        {
            FolderId = root,
            SharingModels = new List<UpsertSharingModelDto>
            {
                new() { SharingUserId = sharee, ShareMode = "Editable" }
            }
        });

        // Người được chia sẻ đổi tên thư mục con do chủ tạo (CreatedBy vẫn là chủ) thành tên thư mục extension
        await RunAsUserAsync("ext-sharee2@local", "Sa@1234", []);
        await SendAsync(new UpdateFolderCommand { FolderId = ownerChild, Name = ExtensionFolder.Name });

        await RunAsDefaultUserAsync();
        CaptureFlashcardResult result = await Capture("cat");

        (await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.FolderId == ownerChild))).Should().BeEmpty();
        List<FolderQuestionSet> links = await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.QuestionSetId == result.QuestionSetId));
        links.Should().ContainSingle().Which.FolderId.Should().NotBe(ownerChild);
    }

    [Test]
    public async Task Backfill_IsIdempotent()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        await AddSettings(me, ExtensionTargetMode.Weekly);
        QuestionSet daily = await ReviewTestData.CreateSetAsync(me, 1, name: "Flashcards 2026-12-01");
        QuestionSet weekly = await ReviewTestData.CreateSetAsync(me, 1, name: "Flashcards 2026-W49");
        await ReviewTestData.CreateSetAsync(me, 1, name: "Flashcards của tôi");

        int first = await RunBackfill();
        int second = await RunBackfill();

        first.Should().Be(2);
        second.Should().Be(0);
        (await ExtensionFolderLinks(me)).Select(x => x.QuestionSetId).Should().BeEquivalentTo(new[] { daily.Id, weekly.Id });
    }

    [Test]
    public async Task Backfill_DoesNotRecreateDeletedFolder()
    {
        SetUtcNow(Now);
        Guid me = await RunAsDefaultUserAsync();
        await AddSettings(me, ExtensionTargetMode.Daily);
        await ReviewTestData.CreateSetAsync(me, 1, name: "Flashcards 2026-12-01");
        (await RunBackfill()).Should().Be(1);
        Folder folder = (await QueryListAsync<Folder>(q => q.Where(x => x.Name == ExtensionFolder.Name))).Single();
        folder.IsDeleted = true;
        await UpdateAsync(folder);

        (await RunBackfill()).Should().Be(0);
        (await QueryListAsync<Folder>(q => q.Where(x => x.Name == ExtensionFolder.Name && !x.IsDeleted))).Should().BeEmpty();
    }

    private static async Task<int> RunBackfill()
    {
        using IServiceScope scope = CreateScope();
        return await ExtensionFolder.BackfillAsync(scope.ServiceProvider.GetRequiredService<IApplicationDbContext>(), CancellationToken.None);
    }
}
