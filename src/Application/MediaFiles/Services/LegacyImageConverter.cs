using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.MediaFiles.Dtos;
using CleanArchitectureBase.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace CleanArchitectureBase.Application.MediaFiles.Services;

/// <summary>Chuyển ảnh JPEG cũ (img/&lt;id&gt;.jpg) sang WebP. Chạy lại được: ảnh đã chuyển thì bỏ qua.</summary>
public interface ILegacyImageConverter
{
    /// <summary>
    /// Nạp id các ảnh còn là JPEG để URL ký đúng img/&lt;id&gt;.jpg cho tới khi chuyển xong (gọi lúc khởi động).
    /// Trả về số ảnh JPEG còn lại.
    /// </summary>
    Task<int> LoadLegacyKeysAsync(CancellationToken ct);

    /// <summary>
    /// Trả về số ảnh đã chuyển trong lần chạy này. Lỗi tạm thời (media-ai chưa sẵn sàng...) -> chuyển nốt các ảnh khác
    /// rồi ném lỗi để Hangfire thử lại; ảnh mất file JPEG (404) thì bỏ qua.
    /// </summary>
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

    private IQueryable<Media> LegacyImages() =>
        _context.Media.Where(m => m.Type == MediaType.Image && !m.IsDeleted && m.ObjectKey.EndsWith(".jpg"));

    public async Task<int> LoadLegacyKeysAsync(CancellationToken ct)
    {
        List<Guid> ids = await LegacyImages().Select(m => m.Id).ToListAsync(ct);
        MediaKeys.MarkLegacyJpeg(ids);
        return ids.Count;
    }

    public async Task<int> ConvertAllAsync(CancellationToken ct)
    {
        int converted = 0;
        int transient = 0;
        HashSet<Guid> failed = new HashSet<Guid>();

        while (true)
        {
            List<Guid> skip = failed.ToList();
            List<Media> batch = await LegacyImages()
                .Where(m => !skip.Contains(m.Id))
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
                    // Một ảnh lỗi không chặn các ảnh còn lại
                    failed.Add(media.Id);
                    if (ex is not MediaAiException { StatusCode: 404 })
                        transient++;
                    _logger.LogWarning(ex, "Cannot convert legacy image {MediaId} to WebP", media.Id);
                }
            }
            await _context.SaveChangesAsync(ct);
            // chỉ ký sang .webp sau khi hàng Media đã lưu key mới
            foreach (Media media in batch.Where(m => !failed.Contains(m.Id)))
                MediaKeys.UnmarkLegacyJpeg(media.Id);
        }

        _logger.LogInformation("Legacy JPEG -> WebP: {Converted} converted, {Failed} failed ({Transient} transient)",
            converted, failed.Count, transient);
        if (transient > 0)
            throw new InvalidOperationException(
                $"{transient} legacy image(s) could not be converted (media-ai unavailable?); Hangfire will retry");
        return converted;
    }
}
