using System.Text.RegularExpressions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.Extension;

/// <summary>Gom các bộ thẻ theo kỳ do extension tạo vào một thư mục, để ôn chung một chỗ.</summary>
public static partial class ExtensionFolder
{
    public const string Name = "Flashcards (Extension)";

    /// <summary>Tên bộ theo kỳ do PeriodSetNamer đặt: ngày, tuần ISO, tháng.</summary>
    [GeneratedRegex(@"^Flashcards \d{4}-(\d{2}-\d{2}|W\d{2}|\d{2})$")]
    private static partial Regex PeriodSetName();

    /// <summary>Thêm bộ vào thư mục extension của người dùng (tạo thư mục nếu chưa có). Người gọi tự SaveChanges.</summary>
    public static async Task AddSetAsync(IApplicationDbContext db, Guid userId, Guid questionSetId, CancellationToken ct)
    {
        Guid folderId = await EnsureFolderAsync(db, userId, ct);
        bool linked = await db.FolderQuestionSets.AnyAsync(x => x.FolderId == folderId && x.QuestionSetId == questionSetId, ct);
        if (!linked)
        {
            db.FolderQuestionSets.Add(new FolderQuestionSet { FolderId = folderId, QuestionSetId = questionSetId });
        }
    }

    /// <summary>Lần đầu (người dùng chưa từng có thư mục): đưa các bộ theo kỳ đã có vào thư mục. Trả số bộ đã thêm; chạy lại trả 0.</summary>
    public static async Task<int> BackfillAsync(IApplicationDbContext db, CancellationToken ct)
    {
        List<Guid> userIds = await db.ExtensionSettings.Select(s => s.UserId).Distinct().ToListAsync(ct);
        int added = 0;
        foreach (Guid userId in userIds)
        {
            var owned = await db.QuestionSetUsers
                .Where(x => x.UserId == userId && x.ShareMode == QuestionSetUserShareMode.Owner
                            && !x.QuestionSet!.IsDeleted && x.QuestionSet.Name.StartsWith("Flashcards "))
                .Select(x => new { x.QuestionSetId, x.QuestionSet!.Name })
                .ToListAsync(ct);
            List<Guid> periodSets = owned.Where(x => PeriodSetName().IsMatch(x.Name)).Select(x => x.QuestionSetId).ToList();
            if (periodSets.Count == 0)
            {
                continue;
            }

            // Chỉ chạy một lần cho mỗi người: đã có thư mục (kể cả đã xoá) thì không đụng tới,
            // để thư mục bị xoá hoặc bộ bị gỡ ra không quay lại sau mỗi lần khởi động
            if (await HasFolderEverAsync(db, userId, ct))
            {
                continue;
            }

            Guid folderId = await EnsureFolderAsync(db, userId, ct);
            foreach (Guid setId in periodSets)
            {
                db.FolderQuestionSets.Add(new FolderQuestionSet { FolderId = folderId, QuestionSetId = setId });
                added++;
            }

            await db.SaveChangesAsync(ct);
        }

        return added;
    }

    /// <summary>
    /// Thư mục extension nằm ở mọi cấp trong cây người dùng làm chủ (dòng Owner chỉ ở gốc), nhiều cái thì lấy cái tạo sớm nhất.
    /// Chỉ nhận thư mục do chính người dùng tạo, hoặc thư mục cũ không có người tạo (BackfillAsync chạy lúc khởi động, không có
    /// người dùng hiện tại nên CreatedBy là null). Người được chia sẻ quyền Editable cũng tạo được thư mục con cùng tên
    /// trong cây của chủ, nên không được nhận thư mục do người khác tạo hoặc người khác sửa lần cuối (đổi tên): bộ thẻ riêng
    /// tư sẽ rơi vào chỗ họ xem được.
    /// </summary>
    private static IQueryable<Folder> OwnedExtensionFolders(IApplicationDbContext db, Guid userId)
    {
        string lowerName = Name.ToLower();
        return db.Folders
            .Where(f => f.Name.ToLower() == lowerName
                        && (f.CreatedBy == userId || f.CreatedBy == null)
                        // người Editable đổi tên một thư mục của chủ thành tên này cũng không được nhận
                        && (f.LastModifiedBy == userId || f.LastModifiedBy == null)
                        && f.AncestorLinks.Any(c => c.Ancestor!.FolderUsers
                            .Any(fu => fu.UserId == userId && fu.ShareMode == FolderShareMode.Owner)));
    }

    private static Task<bool> HasFolderEverAsync(IApplicationDbContext db, Guid userId, CancellationToken ct)
    {
        return OwnedExtensionFolders(db, userId).AnyAsync(ct);
    }

    private static async Task<Guid> EnsureFolderAsync(IApplicationDbContext db, Guid userId, CancellationToken ct)
    {
        Guid? existing = await OwnedExtensionFolders(db, userId)
            .Where(f => !f.IsDeleted)
            .OrderBy(f => f.Created).ThenBy(f => f.Id)
            .Select(f => (Guid?)f.Id)
            .FirstOrDefaultAsync(ct);
        if (existing.HasValue)
        {
            return existing.Value;
        }

        // Thư mục mới ở gốc
        Folder folder = new Folder { Id = Guid.NewGuid(), Name = Name };
        db.Folders.Add(folder);
        db.FolderUsers.Add(new FolderUser { UserId = userId, FolderId = folder.Id, ShareMode = FolderShareMode.Owner });
        await FolderTree.AddLeafAsync(db, folder.Id, null, ct);
        return folder.Id;
    }
}
