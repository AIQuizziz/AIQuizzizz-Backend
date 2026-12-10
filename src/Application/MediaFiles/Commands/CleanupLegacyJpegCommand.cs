using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Security;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.MediaFiles.Commands;

/// <summary>
/// Xoá các file img/&lt;id&gt;.jpg trên MinIO sau khi mọi ảnh đã chuyển sang WebP. Trả về số key đã gửi xoá.
/// Từ chối nếu còn ảnh chưa chuyển (để không làm hỏng ảnh đang dùng).
/// </summary>
[Authorize(Roles = Roles.Administrator)]
public class CleanupLegacyJpegCommand : IRequest<int>
{
}

public class CleanupLegacyJpegCommandHandler : IRequestHandler<CleanupLegacyJpegCommand, int>
{
    private const int BatchSize = 200;

    private readonly IApplicationDbContext _context;
    private readonly IMediaAiClient _mediaAiClient;

    public CleanupLegacyJpegCommandHandler(IApplicationDbContext context, IMediaAiClient mediaAiClient)
    {
        _context = context;
        _mediaAiClient = mediaAiClient;
    }

    public async Task<int> Handle(CleanupLegacyJpegCommand request, CancellationToken cancellationToken)
    {
        int remaining = await _context.Media
            .CountAsync(m => m.Type == MediaType.Image && !m.IsDeleted && m.ObjectKey.EndsWith(".jpg"), cancellationToken);
        if (remaining > 0)
            throw new ErrorCodeException(ErrorCodes.MEDIA_PROCESS_FAILED,
                $"Còn {remaining} ảnh chưa chuyển sang WebP, chưa thể xoá JPEG");

        List<Guid> ids = await _context.Media
            .Where(m => m.Type == MediaType.Image)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        foreach (Guid[] chunk in ids.Chunk(BatchSize))
            await _mediaAiClient.DeleteAsync(chunk.Select(id => $"img/{id}.jpg"), cancellationToken);

        return ids.Count;
    }
}
