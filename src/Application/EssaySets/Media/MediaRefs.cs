using System.Text.RegularExpressions;

namespace CleanArchitectureBase.Application.EssaySets.Media;

/// <summary>
/// Tham chiếu ảnh trong nội dung tự luận: "media:&lt;guid&gt;".
/// Markdown/PlainText: ![](media:&lt;guid&gt;); Html: &lt;img src="media:&lt;guid&gt;"&gt;.
/// </summary>
public static class MediaRefs
{
    private const string GuidPattern = "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";

    private static readonly Regex RefRegex = new Regex($"media:({GuidPattern})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Mọi guid được tham chiếu (không trùng, theo thứ tự xuất hiện)</summary>
    public static IReadOnlyList<Guid> Extract(string? content)
    {
        if (string.IsNullOrEmpty(content))
            return Array.Empty<Guid>();

        List<Guid> ids = new List<Guid>();
        foreach (Match match in RefRegex.Matches(content))
        {
            Guid id = Guid.Parse(match.Groups[1].Value);
            if (!ids.Contains(id))
                ids.Add(id);
        }
        return ids;
    }

    /// <summary>Bỏ mọi tham chiếu tới một ảnh, kể cả cú pháp ảnh bao quanh</summary>
    public static string Strip(string content, Guid mediaId)
    {
        string id = Regex.Escape(mediaId.ToString());
        RegexOptions options = RegexOptions.IgnoreCase;

        string result = Regex.Replace(content, $@"!\[[^\]]*\]\(\s*media:{id}\s*\)", string.Empty, options);
        result = Regex.Replace(result, $@"<img\b[^>]*\bsrc\s*=\s*[""']media:{id}[""'][^>]*>", string.Empty, options);
        result = Regex.Replace(result, $"media:{id}", string.Empty, options);
        return result;
    }
}
