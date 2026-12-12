using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest;

public class SearchFolderTestDto
{
    public Guid FolderTestId { get; set; }
    public string? Name { get; set; }
    public string? CreateBy { get; set; }
    public Guid? ParentId { get; set; }
    public bool HasChildren { get; set; }
    public string? ShareMode { get; set; }
    public List<FolderPathItemDto> Path { get; set; } = new();
}

public class FolderPathItemDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

[Authorize]
public class SearchFolderQuery : IRequest<PaginatedList<SearchFolderTestDto>>
{
    public string? FolderName { get; set; }
    public string? ShareMode { get; set; }
    public Guid? ParentId { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 5;
}

public class SearchFolderQueryValidator : AbstractValidator<SearchFolderQuery>
{
    public SearchFolderQueryValidator()
    {
        RuleFor(x => x.FolderName)
            .MaximumLength(200);
        RuleFor(x => x.ShareMode)
            .Must(mode => new[]
            {
                "Owner", "Editable", "ViewOnly"
            }.Contains(mode) || string.IsNullOrEmpty(mode))
            .WithMessage($"SharedMode phải là Owner, Editable, ViewOnly");
        RuleFor(x => x.PageNumber)
            .GreaterThanOrEqualTo(1).WithMessage("Số trang phải lớn hơn hoặc bằng 1");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100).WithMessage("Kích thước trang phải từ 1 đến 100");
    }
}

public class SearchFolderQueryHandler : IRequestHandler<SearchFolderQuery, PaginatedList<SearchFolderTestDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IFolderTestService _folderTestService;

    public SearchFolderQueryHandler(IApplicationDbContext context, IUser user, IFolderTestService folderTestService)
    {
        _context = context;
        _user = user;
        _folderTestService = folderTestService;
    }

    /// <summary>
    /// Danh sách thư mục, sắp theo tên. ParentId có giá trị: con trực tiếp chưa xoá của nó (cần quyền hiệu lực ở ParentId).
    /// ParentId null, FolderName rỗng: các thư mục gốc theo góc nhìn người gọi (có dòng "hiện trong danh sách" mà không
    /// tổ tiên nào có). ParentId null, FolderName có: mọi thư mục chưa xoá trong cây con của một dòng "hiện trong danh
    /// sách". ShareMode lọc theo quyền hiệu lực. Mỗi phần tử kèm đường dẫn người gọi thấy được.
    /// </summary>
    /// <param name="rq">Request contains ParentId, FolderName, ShareMode, PageNumber, and PageSize information</param>
    /// <param name="cancellationToken">Token to cancel the task</param>
    public async Task<PaginatedList<SearchFolderTestDto>> Handle(SearchFolderQuery rq, CancellationToken cancellationToken)
    {
        Guid userId = _user.UserId ?? throw new ErrorCodeException(ErrorCodes.ACCOUNT_NOTFOUND, "User not found");

        FolderShareMode? shareMode = null;
        if (!string.IsNullOrEmpty(rq.ShareMode) && Enum.TryParse(rq.ShareMode, out FolderShareMode parsedMode))
        {
            shareMode = parsedMode;
        }

        IQueryable<Folder> folders;
        if (rq.ParentId is Guid parentId)
        {
            FolderShareMode? parentMode = await _folderTestService.GetEffectiveShareModeAsync(parentId, cancellationToken);
            if (parentMode == null)
                throw new ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER, "User không có quyền trong folder");

            folders = _context.Folders.Where(f => !f.IsDeleted && f.ParentId == parentId);
        }
        else
        {
            // Thư mục có dòng "hiện trong danh sách" (Owner hoặc đã mở) của người gọi
            IQueryable<Guid> listedIds = _context.FolderUsers
                .Where(fu => fu.UserId == userId
                             && !fu.Folder!.IsDeleted
                             && (fu.ShareMode == FolderShareMode.Owner || fu.IsViewed))
                .Select(fu => fu.FolderId);

            if (string.IsNullOrEmpty(rq.FolderName))
            {
                folders = _context.Folders
                    .Where(f => !f.IsDeleted
                                && listedIds.Contains(f.Id)
                                && !_context.FolderClosures.Any(c => c.DescendantId == f.Id
                                                                     && c.Depth > 0
                                                                     && listedIds.Contains(c.AncestorId)));
            }
            else
            {
                folders = _context.Folders
                    .Where(f => !f.IsDeleted
                                && (listedIds.Contains(f.Id)
                                    || _context.FolderClosures.Any(c => c.DescendantId == f.Id
                                                                        && listedIds.Contains(c.AncestorId))));
            }
        }

        if (!string.IsNullOrEmpty(rq.FolderName))
        {
            string lowerName = rq.FolderName.ToLower();
            folders = folders.Where(f => f.Name.ToLower().Contains(lowerName));
        }

        List<SearchFolderTestDto> items = await FolderListing.LoadAsync(_context, folders, userId, shareMode, cancellationToken);
        PaginatedList<SearchFolderTestDto> page = PaginatedList<SearchFolderTestDto>.Create(items, rq.PageNumber, rq.PageSize);
        await FolderListing.FillPathsAsync(_context, page.Items, userId, cancellationToken);
        return page;
    }
}

/// <summary>Dựng SearchFolderTestDto cho danh sách thư mục và cho thư mục con trong chi tiết thư mục</summary>
internal static class FolderListing
{
    /// <summary>
    /// Tải các thư mục (chưa gồm Path và ParentId: hai trường này chỉ do FillPathsAsync điền theo phần người dùng thấy), gắn quyền hiệu lực của người dùng, lọc theo shareMode nếu có, sắp theo tên
    /// </summary>
    public static async Task<List<SearchFolderTestDto>> LoadAsync(IApplicationDbContext db, IQueryable<Folder> folders,
        Guid userId, FolderShareMode? shareMode, CancellationToken ct)
    {
        List<SearchFolderTestDto> items = await folders
            .Select(f => new SearchFolderTestDto
            {
                FolderTestId = f.Id,
                Name = f.Name,
                CreateBy = f.CreatedByUser!.FullName,
                HasChildren = f.Children.Any(c => !c.IsDeleted)
            })
            .ToListAsync(ct);

        Dictionary<Guid, FolderShareMode> modes = await FolderTree.GetEffectiveShareModesAsync(
            db, items.Select(x => x.FolderTestId).ToList(), userId, ct);
        foreach (SearchFolderTestDto item in items)
        {
            item.ShareMode = modes.TryGetValue(item.FolderTestId, out FolderShareMode mode) ? mode.ToString() : null;
        }

        return items
            .Where(x => shareMode == null || x.ShareMode == shareMode.Value.ToString())
            .OrderBy(x => x.Name, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(x => x.FolderTestId)
            .ToList();
    }

    /// <summary>
    /// Điền Path (đường dẫn người dùng thấy được) cho các phần tử, và đặt lại ParentId theo Path: cha chỉ được trả khi nằm
    /// trong phần người dùng thấy (thư mục ở đỉnh đường dẫn có ParentId null), không lộ id tổ tiên ngoài phần đó
    /// </summary>
    public static async Task FillPathsAsync(IApplicationDbContext db, IReadOnlyCollection<SearchFolderTestDto> items,
        Guid userId, CancellationToken ct)
    {
        if (items.Count == 0)
            return;

        Dictionary<Guid, List<FolderPathItemDto>> paths = await FolderTree.GetVisiblePathsAsync(
            db, items.Select(x => x.FolderTestId).ToList(), userId, ct);
        foreach (SearchFolderTestDto item in items)
        {
            item.Path = paths[item.FolderTestId];
            item.ParentId = item.Path.Count >= 2 ? item.Path[^2].Id : null;
        }
    }
}
