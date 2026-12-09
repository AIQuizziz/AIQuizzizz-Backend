using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace CleanArchitectureBase.Application.MediaFiles.Services;

/// <summary>Chuyển ảnh JPEG cũ (img/&lt;id&gt;.jpg) sang WebP. Chạy lại được: ảnh đã chuyển thì bỏ qua.</summary>
public interface ILegacyImageConverter
{
    /// <summary>Trả về số ảnh đã chuyển trong lần chạy này</summary>
    Task<int> ConvertAllAsync(CancellationToken ct);
}

public class LegacyImageConverter : ILegacyImageConverter
{
    private const int BatchSize = 50;

    private readonly IApplicationDbContext _context;
    private readonly IMediaAiClient _mediaAiClient;
    private readonly ILogger<LegacyImageConverter> _logger;

    public LegacyImageConverter(IApplicationDbContext context, IMediaAiClient mediaAiClient, ILogger<LegacyImageConverter> logger)
    {
        _context = context;
        _mediaAiClient = mediaAiClient;
        _logger = logger;
    }

    public async Task<int> ConvertAllAsync(CancellationToken ct)
    {
        int converted = 0;
        HashSet<Guid> failed = new HashSet<Guid>();

        while (true)
        {
            List<Guid> skip = failed.ToList();
            List<Media> batch = await _context.Media
                .Where(m => m.Type == MediaType.Image && !m.IsDeleted && m.ObjectKey.EndsWith(".jpg") && !skip.Contains(m.Id))
                .OrderBy(m => m.Created)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0)
                break;

            foreach (Media media in batch)
            {
                try
                {
                    MediaProcessResult result = await _mediaAiClient.ConvertToWebpAsync(media.Id, ct);
                    media.ObjectKey = result.ObjectKey;
                    media.ContentType = result.ContentType;
                    media.Size = result.Size;
                    media.Width = result.Width;
                    media.Height = result.Height;
                    converted++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Một ảnh lỗi (vd file đã mất) không chặn các ảnh còn lại; lần chạy sau thử lại
                    failed.Add(media.Id);
                    _logger.LogWarning(ex, "Cannot convert legacy image {MediaId} to WebP", media.Id);
                }
            }
            await _context.SaveChangesAsync(ct);
        }

        _logger.LogInformation("Legacy JPEG -> WebP: {Converted} converted, {Failed} failed", converted, failed.Count);
        return converted;
    }
}
