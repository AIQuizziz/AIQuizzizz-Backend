using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest.Service;

public interface IFolderTestService
{
    /// <summary>Xoá được thư mục: quyền hiệu lực Owner, hoặc người gọi là Administrator/Moderator</summary>
    Task<bool> CanDeleteOrEditFolderTest(Guid folderTestId, CancellationToken cancellationToken);

    /// <summary>Quyền hiệu lực của người gọi là Owner hoặc Editable</summary>
    Task<bool> IsOwnerOrEditor(Guid folderTestId, CancellationToken cancellationToken);

    /// <summary>
    /// Quyền hiệu lực của người gọi: quyền cao nhất (Owner > Editable > ViewOnly) trong các dòng FolderUser của
    /// người đó ở thư mục hoặc tổ tiên của nó. Null nếu thư mục không có/đã xoá hoặc không có dòng nào.
    /// </summary>
    Task<FolderShareMode?> GetEffectiveShareModeAsync(Guid folderId, CancellationToken ct);

    /// <summary>Như GetEffectiveShareModeAsync(folderId, ct) nhưng cho người dùng bất kỳ</summary>
    Task<FolderShareMode?> GetEffectiveShareModeAsync(Guid folderId, Guid userId, CancellationToken ct);

    /// <summary>Chủ của cây chứa thư mục: UserId của dòng Owner ở thư mục hoặc tổ tiên của nó</summary>
    Task<Guid?> GetTreeOwnerIdAsync(Guid folderId, CancellationToken ct);

    /// <summary>
    /// Đã có thư mục anh em chưa xoá trùng tên (đã Trim, không phân biệt hoa thường) chưa. parentId == null: so với các
    /// thư mục gốc có dòng Owner của ownerId; khác null: so với các con trực tiếp của parentId (ownerId bị bỏ qua).
    /// </summary>
    Task<bool> SiblingNameExistsAsync(Guid? parentId, Guid ownerId, string name, Guid? excludeFolderId, CancellationToken ct);
}

public class FolderTestService : IFolderTestService
{
    private readonly IApplicationDbContext _context;
    private readonly IIdentityService _identityService;
    private readonly IUser _user;

    public FolderTestService(IApplicationDbContext context, IUser user, IIdentityService identityService)
    {
        _context = context;
        _user = user;
        _identityService = identityService;
    }

    public async Task<bool> CanDeleteOrEditFolderTest(Guid folderTestId, CancellationToken cancellationToken)
    {
        if (_user.UserId is null)
            return false;

        bool isAdmin = await _identityService.IsInAnyRoleAsync(_user.UserId.Value, Domain.Constants.Roles.Administrator,
            Domain.Constants.Roles.Moderator);
        if (isAdmin)
            return true;

        FolderShareMode? mode = await GetEffectiveShareModeAsync(folderTestId, cancellationToken);
        return mode == FolderShareMode.Owner;
    }

    public async Task<bool> IsOwnerOrEditor(Guid folderTestId, CancellationToken cancellationToken)
    {
        FolderShareMode? mode = await GetEffectiveShareModeAsync(folderTestId, cancellationToken);
        return mode is FolderShareMode.Owner or FolderShareMode.Editable;
    }

    public async Task<FolderShareMode?> GetEffectiveShareModeAsync(Guid folderId, CancellationToken ct)
    {
        if (_user.UserId is null)
            return null;

        return await GetEffectiveShareModeAsync(folderId, _user.UserId.Value, ct);
    }

    public async Task<FolderShareMode?> GetEffectiveShareModeAsync(Guid folderId, Guid userId, CancellationToken ct)
    {
        // Xoá thư mục đánh dấu cả cây con nên chỉ cần xét chính thư mục
        bool exists = await _context.Folders.AnyAsync(f => f.Id == folderId && !f.IsDeleted, ct);
        if (!exists)
            return null;

        // ShareMode lưu dạng chuỗi nên không so thứ tự trong SQL: lấy danh sách về rồi chọn trong bộ nhớ
        List<FolderShareMode> modes = await AncestorOrSelfRows(folderId)
            .Where(fu => fu.UserId == userId)
            .Select(fu => fu.ShareMode)
            .ToListAsync(ct);

        return Highest(modes);
    }

    public async Task<Guid?> GetTreeOwnerIdAsync(Guid folderId, CancellationToken ct)
    {
        return await AncestorOrSelfRows(folderId)
            .Where(fu => fu.ShareMode == FolderShareMode.Owner)
            .Select(fu => (Guid?)fu.UserId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<bool> SiblingNameExistsAsync(Guid? parentId, Guid ownerId, string name, Guid? excludeFolderId,
        CancellationToken ct)
    {
        string lowerName = name.Trim().ToLower();

        IQueryable<Folder> siblings = _context.Folders
            .Where(f => !f.IsDeleted
                        && f.Name.ToLower() == lowerName
                        && (excludeFolderId == null || f.Id != excludeFolderId));

        if (parentId is null)
        {
            siblings = siblings.Where(f => f.ParentId == null
                                           && f.FolderUsers.Any(fu => fu.UserId == ownerId
                                                                      && fu.ShareMode == FolderShareMode.Owner));
        }
        else
        {
            siblings = siblings.Where(f => f.ParentId == parentId);
        }

        return await siblings.AnyAsync(ct);
    }

    /// <summary>
    /// Các dòng FolderUser ở thư mục hoặc tổ tiên chưa xoá của nó (closure DescendantId == folderId). Chính thư mục được tính cả
    /// khi thiếu dòng closure (folderId, folderId, 0).
    /// </summary>
    private IQueryable<FolderUser> AncestorOrSelfRows(Guid folderId)
    {
        // fu.FolderId == folderId: phòng thư mục thiếu dòng closure của chính nó (dữ liệu production đã được migration NestedFolders bù).
        // Dòng ở thư mục đã xoá không cho quyền gì (xoá luôn đánh dấu cả cây con, đây là chặn thêm khi dữ liệu lệch)
        return _context.FolderUsers
            .Where(fu => !fu.Folder!.IsDeleted
                         && (fu.FolderId == folderId
                             || _context.FolderClosures.Any(c => c.DescendantId == folderId && c.AncestorId == fu.FolderId)));
    }

    /// <summary>Quyền cao nhất theo thứ tự Owner > Editable > ViewOnly; null nếu danh sách rỗng</summary>
    internal static FolderShareMode? Highest(List<FolderShareMode> modes)
    {
        if (modes.Contains(FolderShareMode.Owner))
            return FolderShareMode.Owner;
        if (modes.Contains(FolderShareMode.Editable))
            return FolderShareMode.Editable;
        if (modes.Contains(FolderShareMode.ViewOnly))
            return FolderShareMode.ViewOnly;
        return null;
    }
}
