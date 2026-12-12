using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest.Service;

/// <summary>Thao tác trên cây thư mục dựa vào bảng closure FolderClosures (thư mục gốc là cấp 1)</summary>
public static class FolderTree
{
    /// <summary>Số cấp tối đa của cây, thư mục gốc là cấp 1</summary>
    public const int MaxLevel = 100;

    /// <summary>
    /// Thêm dòng closure cho một thư mục mới là lá: (folderId, folderId, 0) và (a, folderId, d + 1) cho mỗi
    /// dòng (a, parentId, d). Chỉ gắn entity vào context, không gọi SaveChanges.
    /// </summary>
    public static async Task AddLeafAsync(IApplicationDbContext db, Guid folderId, Guid? parentId, CancellationToken ct)
    {
        db.FolderClosures.Add(new FolderClosure { AncestorId = folderId, DescendantId = folderId, Depth = 0 });

        if (parentId is null)
            return;

        List<FolderClosure> parentRows = await db.FolderClosures
            .AsNoTracking()
            .Where(c => c.DescendantId == parentId.Value)
            .ToListAsync(ct);

        foreach (FolderClosure row in parentRows)
        {
            db.FolderClosures.Add(new FolderClosure
            {
                AncestorId = row.AncestorId,
                DescendantId = folderId,
                Depth = row.Depth + 1
            });
        }
    }

    /// <summary>
    /// Chuyển thư mục cùng cả nhánh của nó sang cha newParentId (null = ra gốc). Xoá các dòng (a, d) với d thuộc nhánh
    /// và a ngoài nhánh; thêm (a, d, depth(a, newParent) + 1 + depth(folder, d)) cho mọi a là tổ tiên-hoặc-chính
    /// newParent; đặt ParentId. Dòng cũ trùng khoá với dòng mới (a vẫn là tổ tiên, ví dụ chuyển lên một cấp) được sửa
    /// Depth thay vì xoá rồi thêm. Chỉ đổi trên context, không gọi SaveChanges. Người gọi tự kiểm newParentId không
    /// thuộc nhánh và độ sâu.
    /// </summary>
    public static async Task MoveAsync(IApplicationDbContext db, Guid folderId, Guid? newParentId, CancellationToken ct)
    {
        Folder folder = await db.Folders.FirstAsync(f => f.Id == folderId, ct);

        // depth(folder, d) cho mọi d thuộc nhánh (gồm chính folder, depth 0)
        List<FolderClosure> subtreeRows = await db.FolderClosures
            .AsNoTracking()
            .Where(c => c.AncestorId == folderId)
            .ToListAsync(ct);
        List<Guid> subtreeIds = subtreeRows.Select(c => c.DescendantId).ToList();

        // Các dòng nối tổ tiên ngoài nhánh với nhánh (sẽ bị thay)
        List<FolderClosure> outsideRows = await db.FolderClosures
            .Where(c => subtreeIds.Contains(c.DescendantId) && !subtreeIds.Contains(c.AncestorId))
            .ToListAsync(ct);
        Dictionary<(Guid AncestorId, Guid DescendantId), FolderClosure> staleRows =
            outsideRows.ToDictionary(c => (c.AncestorId, c.DescendantId));

        // depth(a, newParent) cho mọi a là tổ tiên-hoặc-chính newParent
        List<FolderClosure> targetRows = newParentId is null
            ? new List<FolderClosure>()
            : await db.FolderClosures
                .AsNoTracking()
                .Where(c => c.DescendantId == newParentId.Value)
                .ToListAsync(ct);

        foreach (FolderClosure target in targetRows)
        {
            foreach (FolderClosure sub in subtreeRows)
            {
                int depth = target.Depth + 1 + sub.Depth;
                if (staleRows.Remove((target.AncestorId, sub.DescendantId), out FolderClosure? existing))
                {
                    existing.Depth = depth;
                    continue;
                }

                db.FolderClosures.Add(new FolderClosure
                {
                    AncestorId = target.AncestorId,
                    DescendantId = sub.DescendantId,
                    Depth = depth
                });
            }
        }

        db.FolderClosures.RemoveRange(staleRows.Values);
        folder.ParentId = newParentId;
    }

    /// <summary>Cấp của thư mục: số dòng closure có DescendantId == folderId (thư mục gốc = 1)</summary>
    public static async Task<int> GetLevelAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)
    {
        return await db.FolderClosures.CountAsync(c => c.DescendantId == folderId, ct);
    }

    /// <summary>Chiều cao của nhánh dưới thư mục: max(Depth) của các dòng AncestorId == folderId (lá = 0)</summary>
    public static async Task<int> GetHeightAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)
    {
        int? height = await db.FolderClosures
            .Where(c => c.AncestorId == folderId)
            .MaxAsync(c => (int?)c.Depth, ct);
        return height ?? 0;
    }

    /// <summary>
    /// Đường dẫn người dùng thấy được tới thư mục, từ trên xuống, kết thúc ở chính nó. Điểm bắt đầu là tổ tiên-hoặc-chính
    /// xa nhất có dòng "hiện trong danh sách" (Owner hoặc IsViewed) của người dùng; không có thì tổ tiên-hoặc-chính xa
    /// nhất có dòng bất kỳ. Rỗng nếu người dùng không có dòng nào (người gọi tự kiểm quyền trước).
    /// </summary>
    public static async Task<List<FolderPathItemDto>> GetVisiblePathAsync(IApplicationDbContext db, Guid folderId, Guid userId,
        CancellationToken ct)
    {
        Dictionary<Guid, List<FolderPathItemDto>> paths = await GetVisiblePathsAsync(db, new[] { folderId }, userId, ct);
        return paths[folderId];
    }

    /// <summary>Như GetVisiblePathAsync cho nhiều thư mục một lúc; mỗi id đầu vào có một phần tử trong kết quả</summary>
    public static async Task<Dictionary<Guid, List<FolderPathItemDto>>> GetVisiblePathsAsync(IApplicationDbContext db,
        IReadOnlyCollection<Guid> folderIds, Guid userId, CancellationToken ct)
    {
        Dictionary<Guid, List<(Guid AncestorId, int Depth)>> ancestors = await AncestorsOrSelfAsync(db, folderIds, ct);
        List<Guid> ancestorIds = ancestors.Values.SelectMany(a => a.Select(x => x.AncestorId)).Distinct().ToList();

        Dictionary<Guid, string> names = await db.Folders
            .Where(f => ancestorIds.Contains(f.Id))
            .Select(f => new { f.Id, f.Name })
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        List<FolderUser> rows = await db.FolderUsers
            .AsNoTracking()
            .Where(fu => fu.UserId == userId && !fu.Folder!.IsDeleted && ancestorIds.Contains(fu.FolderId))
            .ToListAsync(ct);
        HashSet<Guid> withListedRow = rows.Where(IsListed).Select(fu => fu.FolderId).ToHashSet();
        HashSet<Guid> withAnyRow = rows.Select(fu => fu.FolderId).ToHashSet();

        Dictionary<Guid, List<FolderPathItemDto>> result = new();
        foreach (Guid folderId in folderIds.Distinct())
        {
            List<(Guid AncestorId, int Depth)> chain = ancestors[folderId];
            int? start = MaxDepth(chain, withListedRow) ?? MaxDepth(chain, withAnyRow);
            result[folderId] = start is null
                ? new List<FolderPathItemDto>()
                : chain.Where(a => a.Depth <= start.Value)
                    .OrderByDescending(a => a.Depth)
                    .Select(a => new FolderPathItemDto
                    {
                        Id = a.AncestorId,
                        Name = names.GetValueOrDefault(a.AncestorId, string.Empty)
                    })
                    .ToList();
        }

        return result;
    }

    /// <summary>
    /// Quyền hiệu lực của người dùng ở từng thư mục: quyền cao nhất trong các dòng của người đó ở thư mục hoặc tổ tiên
    /// (như IFolderTestService.GetEffectiveShareModeAsync, tính cho nhiều thư mục một lúc). Thư mục không có dòng nào
    /// thì không có trong kết quả. Người gọi tự lọc thư mục đã xoá.
    /// </summary>
    public static async Task<Dictionary<Guid, FolderShareMode>> GetEffectiveShareModesAsync(IApplicationDbContext db,
        IReadOnlyCollection<Guid> folderIds, Guid userId, CancellationToken ct)
    {
        Dictionary<Guid, List<(Guid AncestorId, int Depth)>> ancestors = await AncestorsOrSelfAsync(db, folderIds, ct);
        List<Guid> ancestorIds = ancestors.Values.SelectMany(a => a.Select(x => x.AncestorId)).Distinct().ToList();

        // ShareMode lưu dạng chuỗi nên không so thứ tự trong SQL: lấy danh sách về rồi chọn trong bộ nhớ
        ILookup<Guid, FolderShareMode> modesByFolder = (await db.FolderUsers
                .Where(fu => fu.UserId == userId && !fu.Folder!.IsDeleted && ancestorIds.Contains(fu.FolderId))
                .Select(fu => new { fu.FolderId, fu.ShareMode })
                .ToListAsync(ct))
            .ToLookup(x => x.FolderId, x => x.ShareMode);

        Dictionary<Guid, FolderShareMode> result = new();
        foreach (KeyValuePair<Guid, List<(Guid AncestorId, int Depth)>> entry in ancestors)
        {
            FolderShareMode? mode = FolderTestService.Highest(
                entry.Value.SelectMany(a => modesByFolder[a.AncestorId]).ToList());
            if (mode is not null)
                result[entry.Key] = mode.Value;
        }

        return result;
    }

    /// <summary>Dòng FolderUser "hiện trong danh sách": Owner hoặc đã mở (IsViewed)</summary>
    public static bool IsListed(FolderUser row) => row.ShareMode == FolderShareMode.Owner || row.IsViewed;

    /// <summary>
    /// Tổ tiên-hoặc-chính của từng thư mục kèm Depth (chính nó Depth 0, được thêm cả khi thiếu dòng closure của chính nó)
    /// </summary>
    private static async Task<Dictionary<Guid, List<(Guid AncestorId, int Depth)>>> AncestorsOrSelfAsync(
        IApplicationDbContext db, IReadOnlyCollection<Guid> folderIds, CancellationToken ct)
    {
        List<Guid> ids = folderIds.Distinct().ToList();
        List<FolderClosure> rows = await db.FolderClosures
            .AsNoTracking()
            .Where(c => ids.Contains(c.DescendantId))
            .ToListAsync(ct);
        ILookup<Guid, FolderClosure> byDescendant = rows.ToLookup(c => c.DescendantId);

        Dictionary<Guid, List<(Guid AncestorId, int Depth)>> result = new();
        foreach (Guid id in ids)
        {
            List<(Guid AncestorId, int Depth)> chain = byDescendant[id].Select(c => (c.AncestorId, c.Depth)).ToList();
            if (!chain.Any(a => a.AncestorId == id))
                chain.Add((id, 0));
            result[id] = chain;
        }

        return result;
    }

    private static int? MaxDepth(List<(Guid AncestorId, int Depth)> chain, HashSet<Guid> folderIds)
    {
        return chain.Where(a => folderIds.Contains(a.AncestorId)).Select(a => (int?)a.Depth).Max();
    }

    /// <summary>Id của thư mục và mọi thư mục con cháu (gồm chính nó)</summary>
    public static async Task<List<Guid>> GetSubtreeIdsAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)
    {
        return await db.FolderClosures
            .Where(c => c.AncestorId == folderId)
            .Select(c => c.DescendantId)
            .ToListAsync(ct);
    }
}
