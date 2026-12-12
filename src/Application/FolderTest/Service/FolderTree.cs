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
