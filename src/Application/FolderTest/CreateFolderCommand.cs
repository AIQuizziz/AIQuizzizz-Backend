using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest;

[Authorize]
public class CreateFolderCommand : IRequest<Guid>
{
    public required string FolderName { get; set; }
    public Guid? ParentId { get; set; }
}

public class CreateFolderCommandValidator : AbstractValidator<CreateFolderCommand>
{
    public CreateFolderCommandValidator()
    {
        RuleFor(x => x.FolderName)
            .NotEmpty().WithMessage("Tên folder không được để trống")
            .Must(x => !string.IsNullOrWhiteSpace(x)).WithMessage("Tên folder không được để trống")
            .MaximumLength(200).WithMessage("Tên folder không được vượt quá 200 ký tự");
    }
}

public class CreateFolderCommandHandler : IRequestHandler<CreateFolderCommand, Guid>
{
    public readonly IApplicationDbContext _context;
    public readonly IUser _user;
    private readonly IFolderTestService _folderTestService;

    public CreateFolderCommandHandler(IApplicationDbContext context, IUser user, IFolderTestService folderTestService)
    {
        _context = context;
        _user = user;
        _folderTestService = folderTestService;
    }

    /// <summary>
    /// Tạo thư mục. Thư mục gốc (ParentId null) có dòng Owner cho người tạo; thư mục con cần quyền Owner/Editable
    /// ở thư mục cha, không có dòng FolderUser nào (chủ cây là chủ của thư mục gốc).
    /// </summary>
    /// <param name="rq">Request contains FolderName and optional ParentId</param>
    /// <param name="cancellationToken">Token to cancel the task</param>
    public async Task<Guid> Handle(CreateFolderCommand rq, CancellationToken cancellationToken)
    {
        string folderName = rq.FolderName.Trim();
        Guid userId = _user.UserId ?? throw new ErrorCodeException(ErrorCodes.ACCOUNT_NOTFOUND, $"User with id {_user.UserId} not found");

        if (rq.ParentId is Guid parentId)
        {
            bool parentExists = await _context.Folders.AnyAsync(f => f.Id == parentId && !f.IsDeleted, cancellationToken);
            if (!parentExists)
                throw new ErrorCodeException(ErrorCodes.FOLDER_NOT_FOUND, "Không tìm thấy folder cha");

            if (!await _folderTestService.IsOwnerOrEditor(parentId, cancellationToken))
                throw new ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER,
                    "User không có quyền tạo thư mục con");

            int parentLevel = await FolderTree.GetLevelAsync(_context, parentId, cancellationToken);
            if (parentLevel + 1 > FolderTree.MaxLevel)
                throw new ErrorCodeException(ErrorCodes.FOLDER_TOO_DEEP,
                    $"Thư mục không được sâu quá {FolderTree.MaxLevel} cấp");
        }

        // Không cho trùng tên (không phân biệt hoa thường) với thư mục anh em; thư mục gốc so với các gốc của người tạo
        if (await _folderTestService.SiblingNameExistsAsync(rq.ParentId, userId, folderName, null, cancellationToken))
            throw new ErrorCodeException(ErrorCodes.FOLDER_ALREADY_EXISTS, "Folder đã tồn tại");

        Folder newFolder = new Folder
        {
            Id = Guid.NewGuid(),
            Name = folderName,
            ParentId = rq.ParentId
        };
        _context.Folders.Add(newFolder);

        if (rq.ParentId is null)
        {
            _context.FolderUsers.Add(new FolderUser
            {
                UserId = userId,
                FolderId = newFolder.Id,
                ShareMode = FolderShareMode.Owner
            });
        }

        await FolderTree.AddLeafAsync(_context, newFolder.Id, rq.ParentId, cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        return newFolder.Id;
    }
}
