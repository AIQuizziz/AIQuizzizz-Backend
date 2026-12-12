using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest;

/// <summary>Chuyển thư mục (cùng cả nhánh) vào thư mục ParentId; ParentId null = đưa ra gốc</summary>
[Authorize]
public class MoveFolderCommand : IRequest<Guid>
{
    public Guid FolderId { get; set; }
    public Guid? ParentId { get; set; }
}

public class MoveFolderCommandValidator : AbstractValidator<MoveFolderCommand>
{
    public MoveFolderCommandValidator()
    {
        RuleFor(x => x.FolderId)
            .NotEmpty().WithMessage("FolderId không được để trống");
    }
}

public class MoveFolderCommandHandler : IRequestHandler<MoveFolderCommand, Guid>
{
    private readonly IApplicationDbContext _context;
    private readonly IFolderTestService _folderTestService;
    private readonly IUser _user;

    public MoveFolderCommandHandler(IApplicationDbContext context, IFolderTestService folderTestService, IUser user)
    {
        _context = context;
        _folderTestService = folderTestService;
        _user = user;
    }

    /// <summary>
    /// Kiểm theo thứ tự: thư mục và đích tồn tại chưa xoá; người gọi có quyền hiệu lực Owner ở cả hai; đích không thuộc
    /// nhánh của thư mục; cấp đích + 1 + chiều cao nhánh ≤ MaxLevel; không trùng tên anh em ở chỗ mới; đích là cha
    /// hiện tại thì không đổi gì. Gốc → trong: xoá dòng Owner của thư mục; trong → gốc: thêm dòng Owner cho người gọi.
    /// Mọi thay đổi lưu trong một lần SaveChanges.
    /// </summary>
    public async Task<Guid> Handle(MoveFolderCommand rq, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId ?? throw new ErrorCodeException(ErrorCodes.ACCOUNT_NOTFOUND, "Không tìm thấy user");

        Folder? folder = await _context.Folders
            .FirstOrDefaultAsync(f => f.Id == rq.FolderId && !f.IsDeleted, cancellationToken);
        if (folder is null)
            throw new ErrorCodeException(ErrorCodes.FOLDER_NOT_FOUND, "Không tìm thấy folder");

        if (rq.ParentId is Guid parentId
            && !await _context.Folders.AnyAsync(f => f.Id == parentId && !f.IsDeleted, cancellationToken))
            throw new ErrorCodeException(ErrorCodes.FOLDER_NOT_FOUND, "Không tìm thấy folder đích");

        bool ownsFolder = await _folderTestService.GetEffectiveShareModeAsync(folder.Id, cancellationToken)
                          == FolderShareMode.Owner;
        bool ownsTarget = rq.ParentId is null
                          || await _folderTestService.GetEffectiveShareModeAsync(rq.ParentId.Value, cancellationToken)
                          == FolderShareMode.Owner;
        if (!ownsFolder || !ownsTarget)
            throw new ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER,
                "User phải là chủ của cả thư mục và thư mục đích");

        if (rq.ParentId is Guid targetId)
        {
            List<Guid> subtreeIds = await FolderTree.GetSubtreeIdsAsync(_context, folder.Id, cancellationToken);
            if (subtreeIds.Contains(targetId))
                throw new ErrorCodeException(ErrorCodes.FOLDER_MOVE_INTO_ITSELF,
                    "Không chuyển được thư mục vào chính nó hoặc thư mục con của nó");

            int targetLevel = await FolderTree.GetLevelAsync(_context, targetId, cancellationToken);
            int height = await FolderTree.GetHeightAsync(_context, folder.Id, cancellationToken);
            if (targetLevel + 1 + height > FolderTree.MaxLevel)
                throw new ErrorCodeException(ErrorCodes.FOLDER_TOO_DEEP,
                    $"Thư mục không được sâu quá {FolderTree.MaxLevel} cấp");
        }

        // Ra gốc thì so với các thư mục gốc của người gọi (người gọi sẽ là chủ)
        if (await _folderTestService.SiblingNameExistsAsync(rq.ParentId, userId, folder.Name, folder.Id,
                cancellationToken))
            throw new ErrorCodeException(ErrorCodes.FOLDER_ALREADY_EXISTS, "Folder đã tồn tại");

        if (folder.ParentId == rq.ParentId)
            return folder.Id;

        bool wasRoot = folder.ParentId is null;
        await FolderTree.MoveAsync(_context, folder.Id, rq.ParentId, cancellationToken);

        if (wasRoot)
        {
            // Dòng Owner chỉ ở thư mục gốc: vào trong thì quyền chủ đến từ cây mới
            List<FolderUser> ownerRows = await _context.FolderUsers
                .Where(fu => fu.FolderId == folder.Id && fu.ShareMode == FolderShareMode.Owner)
                .ToListAsync(cancellationToken);
            _context.FolderUsers.RemoveRange(ownerRows);
        }
        else if (rq.ParentId is null)
        {
            FolderUser? callerRow = await _context.FolderUsers
                .FirstOrDefaultAsync(fu => fu.FolderId == folder.Id && fu.UserId == userId, cancellationToken);
            if (callerRow is null)
            {
                _context.FolderUsers.Add(new FolderUser
                {
                    UserId = userId,
                    FolderId = folder.Id,
                    ShareMode = FolderShareMode.Owner
                });
            }
            else
            {
                callerRow.ShareMode = FolderShareMode.Owner;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);

        return folder.Id;
    }
}
