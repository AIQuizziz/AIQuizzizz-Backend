using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.MediaFiles.Dtos;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets.Media;

public interface IEssayMediaService
{
    /// <summary>
    /// Kiểm tra ảnh được tham chiếu trong nội dung mới: phải là ảnh chưa xoá, không vi phạm, và là của người lưu
    /// hoặc đã có sẵn trong nội dung trước đó (giữ ảnh của cộng tác viên khi sửa).
    /// </summary>
    Task EnsureAllowedAsync(string? newContent, string? previousContent, Guid userId, CancellationToken ct);

    /// <summary>guid ảnh hợp lệ -> presigned URL. Ảnh đã xoá/vi phạm không có trong map.</summary>
    Task<Dictionary<Guid, string>> BuildUrlMapAsync(IEnumerable<string?> contents, CancellationToken ct);
}

public class EssayMediaService : IEssayMediaService
{
    private readonly IApplicationDbContext _context;

    public EssayMediaService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task EnsureAllowedAsync(string? newContent, string? previousContent, Guid userId, CancellationToken ct)
    {
        IReadOnlyList<Guid> ids = MediaRefs.Extract(newContent);
        if (ids.Count == 0)
            return;

        HashSet<Guid> previous = MediaRefs.Extract(previousContent).ToHashSet();

        var medias = await _context.Media
            .Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.OwnerId, m.Type, m.IsDeleted, m.ModerationStatus })
            .ToListAsync(ct);

        foreach (Guid id in ids)
        {
            var media = medias.FirstOrDefault(m => m.Id == id);
            bool valid = media != null
                         && media.Type == MediaType.Image
                         && !media.IsDeleted
                         && media.ModerationStatus != MediaModerationStatus.Violated
                         && (media.OwnerId == userId || previous.Contains(id));
            if (!valid)
                throw new ErrorCodeException(ErrorCodes.ESSAY_MEDIA_NOT_ALLOWED, "Ảnh không hợp lệ hoặc không thuộc về bạn");
        }
    }

    public async Task<Dictionary<Guid, string>> BuildUrlMapAsync(IEnumerable<string?> contents, CancellationToken ct)
    {
        List<Guid> ids = contents.SelectMany(MediaRefs.Extract).Distinct().ToList();
        Dictionary<Guid, string> map = new Dictionary<Guid, string>();
        if (ids.Count == 0)
            return map;

        List<Guid> valid = await _context.Media
            .Where(m => ids.Contains(m.Id)
                        && m.Type == MediaType.Image
                        && !m.IsDeleted
                        && m.ModerationStatus != MediaModerationStatus.Violated)
            .Select(m => m.Id)
            .ToListAsync(ct);

        foreach (Guid id in ids.Where(valid.Contains))
        {
            string? url = MediaKeys.SignedUrl(MediaKeys.MainKey(id, MediaType.Image), MediaKeys.ImageTtl);
            if (url != null)
                map[id] = url;
        }
        return map;
    }
}
