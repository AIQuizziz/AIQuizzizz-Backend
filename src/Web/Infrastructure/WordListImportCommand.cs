using System.Text.Json;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.WordLists;

namespace CleanArchitectureBase.Web.Infrastructure;

/// <summary>
/// Lệnh chạy một lần: <c>dotnet CleanArchitectureBase.Web.dll import-wordlist &lt;file.json&gt; &lt;userId&gt; [--refresh]</c>.
/// Ghi thư mục + bộ thẻ vào database theo tài khoản userId rồi thoát (không mở cổng HTTP).
/// <c>--refresh</c>: tra lại và thay mặt sau của các thẻ đã có mà chưa ai sửa.
/// </summary>
public static class WordListImportCommand
{
    public const string Name = "import-wordlist";

    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        if (args.Length < 3 || !Guid.TryParse(args[2], out Guid userId))
        {
            Console.Error.WriteLine($"Cách dùng: {Name} <file.json> <userId> [--refresh]");
            return 2;
        }

        WordListImportFile? file = JsonSerializer.Deserialize<WordListImportFile>(
            await File.ReadAllTextAsync(args[1]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (file == null || file.FolderPath.Count == 0 || file.Levels.Count == 0)
        {
            Console.Error.WriteLine("File không có FolderPath hoặc Levels");
            return 2;
        }

        CliUser.Impersonate(app, userId);
        if (!await CliUser.ExistsAsync(app, userId))
        {
            return 2;
        }

        using IServiceScope scope = app.Services.CreateScope();
        IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        WordListImporter importer = new(db,
            scope.ServiceProvider.GetRequiredService<IDictionaryLookupService>(),
            scope.ServiceProvider.GetRequiredService<ITranslationService>());
        bool refresh = args.Skip(3).Contains("--refresh");
        WordListImportReport report = await importer.RunAsync(userId, file, Console.WriteLine, CancellationToken.None, refresh);
        Console.WriteLine(JsonSerializer.Serialize(report));
        return 0;
    }
}
