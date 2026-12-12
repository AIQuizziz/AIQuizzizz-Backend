using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.FolderTest;

public class QuestionSetInFolderDto
{
    public Guid QuestionSetId { get; set; }
    public string? FolderName { get; set; }
    public string? Name { get; set; }
    public string? VisibilityMode { get; set; }
    public int NumberOfQuestion { get; set; }
    public DateTime? DateCreated { get; set; }
    public string? CreateBy { get; set; }
}

public class SearchQuestionSetInFolderDto
{
    public string? FolderName { get; set; }
    public PaginatedList<QuestionSetInFolderDto> QuestionSets { get; set; } = null!;
    public List<FolderPathItemDto> Path { get; set; } = new();
    public string? ShareMode { get; set; }
    public List<SearchFolderTestDto> SubFolders { get; set; } = new();
}

[Authorize]
public class SearchQuestionSetInFolderQuery : IRequest<SearchQuestionSetInFolderDto>
{
    /// <summary>
    /// Id of the folder want to retrieve question sets
    /// </summary>
    public Guid? FolderId { get; set; }
    public string? QuestionSetName { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 5;
}

public class SearchQuestionSetInFolderQueryValidator : AbstractValidator<SearchQuestionSetInFolderQuery>
{
    public SearchQuestionSetInFolderQueryValidator()
    {
        RuleFor(x => x.FolderId)
            .NotEmpty().WithMessage("FolderId không được null");
    }
}

public class SearchQuestionSetInFolderQueryHandler : IRequestHandler<SearchQuestionSetInFolderQuery, SearchQuestionSetInFolderDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IUser _user;
    private readonly IFolderTestService _folderTestService;

    public SearchQuestionSetInFolderQueryHandler(IApplicationDbContext context, IUser user, IFolderTestService folderTestService)
    {
        _context = context;
        _user = user;
        _folderTestService = folderTestService;
    }

    /// <summary>
    /// The function searches question sets in a folder by name, returning a paginated list
    /// </summary>
    /// <param name="rq">Request contains FolderId, QuestionSetName, PageNumber, and PageSize information</param>
    /// <param name="cancellationToken">Token to cancel the task</param>
    public async Task<SearchQuestionSetInFolderDto> Handle(SearchQuestionSetInFolderQuery rq, CancellationToken cancellationToken)
    {
        Guid folderId = rq.FolderId!.Value;
        // Quyền hiệu lực (kế thừa từ tổ tiên); null cả khi thư mục không có hoặc đã xoá
        FolderShareMode? mode = await _folderTestService.GetEffectiveShareModeAsync(folderId, cancellationToken);
        if (mode == null)
            throw new ErrorCodeException(ErrorCodes.USER_NOT_HAVE_PERMISSION_IN_FOLDER, "User không có quyền trong folder");

        string folderName = await _context.Folders
            .Where(f => f.Id == folderId)
            .Select(f => f.Name)
            .FirstAsync(cancellationToken);

        // Mở thư mục chỉ đặt IsViewed cho dòng trực tiếp của người gọi ở chính thư mục này (nếu có)
        FolderUser? directRow = await _context.FolderUsers
            .FirstOrDefaultAsync(x => x.FolderId == folderId && x.UserId == _user.UserId, cancellationToken);
        if (directRow != null)
            directRow.IsViewed = true;

        var questionSets = _context.FolderQuestionSets
            .Where(f => f.FolderId == rq.FolderId && f.Folder != null && f.Folder.IsDeleted == false && f.QuestionSet!.IsDeleted == false && f.QuestionSet.Kind == QuestionSetKind.Quiz
                        && (string.IsNullOrEmpty(rq.QuestionSetName) || f.QuestionSet!.Name.ToLower().Contains(rq.QuestionSetName.ToLower())))
            .OrderByDescending(f => f.Created)
            .Select(f => new QuestionSetInFolderDto
            {
                QuestionSetId = f.QuestionSet!.Id,
                Name = f.QuestionSet.Name,
                FolderName = f.Folder!.Name,
                VisibilityMode = f.QuestionSet.VisibilityMode.ToString(),
                NumberOfQuestion = f.QuestionSet.QuestionCount,
                DateCreated = f.QuestionSet.Created.UtcDateTime,
                CreateBy = f.QuestionSet.CreatedByUser!.FullName,
            });

        var page = await PaginatedList<QuestionSetInFolderDto>.CreateAsync(
            questionSets,
            rq.PageNumber,
            rq.PageSize
        );

        await _context.SaveChangesAsync(cancellationToken);

        // Sau SaveChanges: đường dẫn bắt đầu theo dòng "hiện trong danh sách", gồm cả IsViewed vừa đặt
        Guid userId = _user.UserId!.Value;
        List<FolderPathItemDto> path = await FolderTree.GetVisiblePathAsync(_context, folderId, userId, cancellationToken);

        List<SearchFolderTestDto> subFolders = await FolderListing.LoadAsync(_context,
            _context.Folders.Where(f => !f.IsDeleted && f.ParentId == folderId), userId, null, cancellationToken);
        await FolderListing.FillPathsAsync(_context, subFolders, userId, cancellationToken);

        return new SearchQuestionSetInFolderDto
        {
            FolderName = folderName,
            QuestionSets = page,
            Path = path,
            ShareMode = mode.Value.ToString(),
            SubFolders = subFolders
        };
    }
}
