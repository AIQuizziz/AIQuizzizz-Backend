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

    /// <summary>Id của thư mục và mọi thư mục con cháu (gồm chính nó)</summary>
    public static async Task<List<Guid>> GetSubtreeIdsAsync(IApplicationDbContext db, Guid folderId, CancellationToken ct)
    {
        return await db.FolderClosures
            .Where(c => c.AncestorId == folderId)
            .Select(c => c.DescendantId)
            .ToListAsync(ct);
    }
}
