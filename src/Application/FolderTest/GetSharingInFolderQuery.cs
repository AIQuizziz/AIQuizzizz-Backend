using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Dto;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest;

[Authorize]
public class GetSharingInFolderQuery : IRequest<ResourceShareDto>
{
    public Guid FolderId { get; set; }
}

public class GetSharingInFolderQueryValidator : AbstractValidator<GetSharingInFolderQuery>
{
    public GetSharingInFolderQueryValidator()
    {
        RuleFor(x => x.FolderId)
            .NotEmpty().WithMessage("FolderId không được trống");
    }
}

public class GetSharingInFolderQueryHandler : IRequestHandler<GetSharingInFolderQuery, ResourceShareDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IFolderTestService _folderTestService;
    private readonly IUser _user;

    public GetSharingInFolderQueryHandler(IApplicationDbContext context, IFolderTestService folderTestService, IUser user)
    {
        _context = context;
        _folderTestService = folderTestService;
        _user = user;
    }

    /// <summary>
    /// Dòng chia sẻ trực tiếp của thư mục và dòng kế thừa từ tổ tiên: mỗi người một dòng với quyền cao nhất; hoà thì
    /// ưu tiên dòng trực tiếp, rồi tới nguồn gần thư mục nhất. Nguồn nằm trên phần cây người gọi thấy (từ tổ tiên cao
    /// nhất người gọi có dòng trở xuống) được báo là tổ tiên cao nhất người gọi thấy, để không lộ tên thư mục cha.
    /// </summary>
    public async Task<ResourceShareDto> Handle(GetSharingInFolderQuery rq, CancellationToken cancellationToken)
    {
        Folder? folder = await _context.Folders
            .Where(x => x.Id == rq.FolderId && x.IsDeleted == false)
            .FirstOrDefaultAsync(cancellationToken);
        if (folder == null)
            throw new ErrorCodeException(ErrorCodes.FOLDER_NOT_FOUND, "Không tìm thấy folder");

        if (!await _folderTestService.IsOwnerOrEditor(rq.FolderId, cancellationToken))
            throw new ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER,
                "User không có quyền trong folder");

        // Chính thư mục (độ sâu 0) và các tổ tiên thật sự của nó (độ sâu > 0)
        List<SourceFolder> sources = await _context.FolderClosures
            .Where(c => c.DescendantId == rq.FolderId && c.Depth > 0)
            .Select(c => new SourceFolder(c.AncestorId, c.Depth, c.Ancestor!.Name))
            .ToListAsync(cancellationToken);
        sources.Add(new SourceFolder(folder.Id, 0, folder.Name));
        Dictionary<Guid, SourceFolder> sourceById = sources.ToDictionary(x => x.Id);
        List<Guid> sourceIds = sourceById.Keys.ToList();

        List<FolderUser> rows = await _context.FolderUsers
            .Include(x => x.User)
            .Where(x => sourceIds.Contains(x.FolderId))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        Guid callerId = _user.UserId!.Value;
        int visibleDepth = rows
            .Where(x => x.UserId == callerId)
            .Select(x => sourceById[x.FolderId].Depth)
            .DefaultIfEmpty(0)
            .Max();
        SourceFolder visibleTop = sources.First(x => x.Depth == visibleDepth);

        // ShareMode lưu dạng chuỗi nên chọn quyền cao nhất trong bộ nhớ
        List<SharingModelDto> sharedModes = rows
            .GroupBy(x => x.UserId)
            .Select(g => g
                .OrderBy(x => Rank(x.ShareMode))
                .ThenBy(x => sourceById[x.FolderId].Depth)
                .First())
            // Quyền cao trước (Owner, Editable, ViewOnly); cùng quyền thì dòng trực tiếp trước dòng thừa hưởng,
            // rồi theo tên và UserId để thứ tự không đổi giữa các lần gọi
            .OrderBy(x => Rank(x.ShareMode))
            .ThenBy(x => sourceById[x.FolderId].Depth == 0 ? 0 : 1)
            .ThenBy(x => x.User!.FullName, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(x => x.UserId)
            .Select(x =>
            {
                SourceFolder source = sourceById[x.FolderId];
                SourceFolder? shown = source.Depth == 0 ? null : source.Depth > visibleDepth ? visibleTop : source;
                return new SharingModelDto
                {
                    ShareMode = x.ShareMode.ToString(),
                    UserId = x.User!.Id,
                    FullName = x.User.FullName,
                    InheritedFromFolderId = shown?.Id,
                    InheritedFromFolderName = shown?.Name
                };
            })
            .ToList();

        return new ResourceShareDto
        {
            Id = rq.FolderId,
            SharingModel = sharedModes
        };
    }

    private static int Rank(FolderShareMode mode) => mode switch
    {
        FolderShareMode.Owner => 0,
        FolderShareMode.Editable => 1,
        _ => 2
    };

    private sealed record SourceFolder(Guid Id, int Depth, string Name);
}
