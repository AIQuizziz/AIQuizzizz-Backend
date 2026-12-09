using CleanArchitectureBase.Application.EssaySets.Media;
using CleanArchitectureBase.Application.Questions.Utils;
using CleanArchitectureBase.Domain.Entities;

namespace CleanArchitectureBase.Application.EssaySets;

/// <summary>Quy tắc chung cho nội dung câu hỏi và câu trả lời tự luận</summary>
public static class EssayContentRules
{
    public const int MaxLength = 20000;

    /// <summary>Không rỗng/chỉ khoảng trắng (trừ khi có ảnh), tối đa 20000 ký tự</summary>
    public static IRuleBuilderOptions<T, string?> EssayContent<T>(this IRuleBuilder<T, string?> rule) =>
        rule
            .Must(content => !string.IsNullOrWhiteSpace(content) || MediaRefs.Extract(content).Count > 0)
            .WithMessage("Nội dung không được để trống")
            .Must(content => (content ?? string.Empty).Length <= MaxLength)
            .WithMessage($"Nội dung không được vượt quá {MaxLength} ký tự");

    /// <summary>Bắt buộc là PlainText, Markdown hoặc Html</summary>
    public static IRuleBuilderOptions<T, string?> EssayFormat<T>(this IRuleBuilder<T, string?> rule) =>
        rule
            .NotEmpty().WithMessage("Định dạng không được để trống")
            .Must(TextFormatHelper.IsValid).WithMessage("Định dạng phải là PlainText, Markdown hoặc Html");

    public static TextFormat ParseFormat(string? format) => TextFormatHelper.Resolve(format, TextFormat.PlainText);
}
