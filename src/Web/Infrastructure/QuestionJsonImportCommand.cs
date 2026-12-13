using System.Text.Json;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.QuestionSets.QuestionJson;

namespace CleanArchitectureBase.Web.Infrastructure;

/// <summary>
/// Lệnh chạy một lần: <c>dotnet CleanArchitectureBase.Web.dll import-questions &lt;file.json&gt; &lt;userId&gt; [folderId]</c>.
/// Tạo một bộ câu hỏi (Private) từ file JSON định dạng aiquizzizz/questions theo tài khoản userId, tùy chọn đưa vào thư mục, rồi thoát.
/// </summary>
public static class QuestionJsonImportCommand
{
    public const string Name = "import-questions";

    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        Guid folderId = Guid.Empty;
        if (args.Length < 3 || !Guid.TryParse(args[2], out Guid userId) || (args.Length > 3 && !Guid.TryParse(args[3], out folderId)))
        {
            Console.Error.WriteLine($"Cách dùng: {Name} <file.json> <userId> [folderId]");
            return 2;
        }
        CliUser.Impersonate(app, userId);
        if (!await CliUser.ExistsAsync(app, userId))
        {
            return 2;
        }

        using IServiceScope scope = app.Services.CreateScope();
        ISender sender = scope.ServiceProvider.GetRequiredService<ISender>();
        QuestionJsonImportResult result = await QuestionJsonImporter.ImportAsync(sender,
            scope.ServiceProvider.GetRequiredService<IFolderTestService>(), await File.ReadAllTextAsync(args[1]),
            folderId == Guid.Empty ? null : folderId, CancellationToken.None);
        Console.WriteLine(JsonSerializer.Serialize(result, QuestionJsonFormat.SerializerOptions));
        return result.Errors.Count == 0 ? 0 : 1;
    }
}
