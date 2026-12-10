using System.Text.RegularExpressions;
using CleanArchitectureBase.Application.Common.Interfaces;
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

    /// <summary>Đưa các bộ theo kỳ đã có của người dùng extension vào thư mục. Trả số bộ đã thêm; chạy lại trả 0.</summary>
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

            Guid folderId = await EnsureFolderAsync(db, userId, ct);
            List<Guid> already = await db.FolderQuestionSets
                .Where(x => x.FolderId == folderId)
                .Select(x => x.QuestionSetId)
                .ToListAsync(ct);
            foreach (Guid setId in periodSets.Except(already))
            {
                db.FolderQuestionSets.Add(new FolderQuestionSet { FolderId = folderId, QuestionSetId = setId });
                added++;
            }

            await db.SaveChangesAsync(ct);
        }

        return added;
    }

    private static async Task<Guid> EnsureFolderAsync(IApplicationDbContext db, Guid userId, CancellationToken ct)
    {
        string lowerName = Name.ToLower();
        Guid? existing = await db.FolderUsers
            .Where(x => x.UserId == userId && x.ShareMode == FolderShareMode.Owner
                        && !x.Folder!.IsDeleted && x.Folder.Name.ToLower() == lowerName)
            .Select(x => (Guid?)x.FolderId)
            .FirstOrDefaultAsync(ct);
        if (existing.HasValue)
        {
            return existing.Value;
        }


        Folder folder = new Folder { Id = Guid.NewGuid(), Name = Name };
        db.Folders.Add(folder);
        db.FolderUsers.Add(new FolderUser { UserId = userId, FolderId = folder.Id, ShareMode = FolderShareMode.Owner });
        return folder.Id;
    }
}
