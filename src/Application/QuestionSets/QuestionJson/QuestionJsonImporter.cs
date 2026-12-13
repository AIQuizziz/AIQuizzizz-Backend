using CleanArchitectureBase.Application.FolderTest;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.QuestionSets.Commands;
using CleanArchitectureBase.Application.QuestionSets.Dtos;

namespace CleanArchitectureBase.Application.QuestionSets.QuestionJson;

public class QuestionJsonImportResult
{
    public Guid? QuestionSetId { get; set; }
    public int QuestionCount { get; set; }
    /// <summary>Lỗi theo từng câu ("Câu 3: ..."). Có lỗi thì không tạo gì.</summary>
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// Tạo một bộ câu hỏi từ JSON công khai (<see cref="QuestionJsonFormat"/>) cho người dùng hiện tại, giống thao tác
/// "Nhập JSON" rồi "Tạo bộ" trên web: cùng parser, cùng <see cref="CreateQuestionSetCommand"/> (validator, plan...),
/// rồi tùy chọn đưa bộ vào một thư mục qua <see cref="AddQuestionSetToFolderCommand"/> (kiểm quyền thư mục).
/// Một câu không hợp lệ là không tạo gì cả.
/// </summary>
public static class QuestionJsonImporter
{
    public static async Task<QuestionJsonImportResult> ImportAsync(ISender sender, IFolderTestService folders, string json,
        Guid? folderId, CancellationToken cancellationToken)
    {
        ParsedQuestionJson parsed = QuestionJsonParser.Parse(json);
        QuestionJsonImportResult result = new() { QuestionCount = parsed.Questions.Count };

        result.Errors.AddRange(parsed.Questions
            .Where(q => q.Errors.Count > 0)
            .Select(q => $"Câu {q.Index}: {string.Join("; ", q.Errors)}"));
        if (string.IsNullOrWhiteSpace(parsed.QuestionSet?.Name))
        {
            result.Errors.Add("Thiếu questionSet.name");
        }
        // kiểm thư mục trước khi tạo bộ, để không sót lại một bộ nằm ngoài thư mục
        if (folderId.HasValue && !await folders.IsOwnerOrEditor(folderId.Value, cancellationToken))
        {
            result.Errors.Add($"Không có thư mục {folderId} hoặc không có quyền sửa thư mục");
        }
        if (result.Errors.Count > 0)
        {
            return result;
        }

        Guid setId = await sender.Send(new CreateQuestionSetCommand
        {
            Name = parsed.QuestionSet!.Name!.Trim(),
            Description = parsed.QuestionSet.Description,
            Tags = parsed.QuestionSet.Tags ?? new List<string>(),
            Questions = parsed.Questions.Cast<CreateUpdateQuestionDto>().ToList()
        }, cancellationToken);
        result.QuestionSetId = setId;

        if (folderId.HasValue)
        {
            await sender.Send(new AddQuestionSetToFolderCommand { FolderId = folderId.Value, QuestionSetId = setId },
                cancellationToken);
        }

        return result;
    }
}
