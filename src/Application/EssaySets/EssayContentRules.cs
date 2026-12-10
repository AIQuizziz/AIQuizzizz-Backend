using System.Text.RegularExpressions;
using CleanArchitectureBase.Application.Questions.Utils;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets;

/// <summary>Quy tắc chung cho nội dung câu hỏi và câu trả lời tự luận</summary>
public static class EssayContentRules
{
    public const int MaxLength = 20000;

    // nguồn ảnh: ![..](src) của Markdown/PlainText và <img src=..> của Html (Markdown cũng nhận HTML thô)
    private static readonly Regex MarkdownImageSrc = new(@"!\[[^\]]*\]\(\s*<?([^)\s>]*)", RegexOptions.Compiled);
    private static readonly Regex HtmlImageSrc =
        new(@"<img\b[^>]*?\bsrc\s*=\s*[""']?([^""'\s>]*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Tag = new(@"<[^>]*>", RegexOptions.Compiled);

    private static IEnumerable<string> ImageSources(string content) =>
        MarkdownImageSrc.Matches(content).Concat(HtmlImageSrc.Matches(content)).Select(m => m.Groups[1].Value.Trim());

    private static bool IsMediaRef(string src) => src.StartsWith("media:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Có chữ thật (bỏ thẻ HTML, &amp;nbsp;) hoặc có ít nhất một ảnh đã tải lên</summary>
    private static bool HasContent(string? content)
    {
        if (string.IsNullOrEmpty(content))
            return false;
        string text = Tag.Replace(content, " ").Replace("&nbsp;", " ", StringComparison.OrdinalIgnoreCase);
        return !string.IsNullOrWhiteSpace(text) || ImageSources(content).Any(IsMediaRef);
    }

    /// <summary>
    /// Ảnh chỉ được là ảnh đã tải lên (media:&lt;guid&gt;): ảnh từ trang ngoài bỏ qua kiểm duyệt, giới hạn theo gói
    /// và lộ IP người xem cho bên thứ ba
    /// </summary>
    private static bool HasOnlyUploadedImages(string? content) =>
        string.IsNullOrEmpty(content) || ImageSources(content).All(IsMediaRef);

    /// <summary>Không rỗng/chỉ khoảng trắng (trừ khi có ảnh), chỉ ảnh đã tải lên, tối đa 20000 ký tự</summary>
    public static IRuleBuilderOptions<T, string?> EssayContent<T>(this IRuleBuilder<T, string?> rule) =>
        rule
            .Must(HasContent)
            .WithMessage("Nội dung không được để trống")
            .Must(HasOnlyUploadedImages)
            .WithMessage("Chỉ được chèn ảnh tải lên từ máy, không dùng ảnh từ trang khác")
            .Must(content => (content ?? string.Empty).Length <= MaxLength)
            .WithMessage($"Nội dung không được vượt quá {MaxLength} ký tự");

    /// <summary>Bắt buộc là PlainText, Markdown hoặc Html</summary>
    public static IRuleBuilderOptions<T, string?> EssayFormat<T>(this IRuleBuilder<T, string?> rule) =>
        rule
            .NotEmpty().WithMessage("Định dạng không được để trống")
            .Must(TextFormatHelper.IsValid).WithMessage("Định dạng phải là PlainText, Markdown hoặc Html");

    public static TextFormat ParseFormat(string? format) => TextFormatHelper.Resolve(format, TextFormat.PlainText);
}
