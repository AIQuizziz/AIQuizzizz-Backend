using System.Security.Claims;
using System.Text.Json;
using CleanArchitectureBase.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using CleanArchitectureBase.Application.WordLists;

namespace CleanArchitectureBase.Web.Infrastructure;

/// <summary>
/// Lệnh chạy một lần: <c>dotnet CleanArchitectureBase.Web.dll import-wordlist &lt;file.json&gt; &lt;userId&gt;</c>.
/// Ghi thư mục + bộ thẻ vào database theo tài khoản userId rồi thoát (không mở cổng HTTP).
/// </summary>
public static class WordListImportCommand
{
    public const string Name = "import-wordlist";

    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        if (args.Length < 3 || !Guid.TryParse(args[2], out Guid userId))
        {
            Console.Error.WriteLine($"Cách dùng: {Name} <file.json> <userId>");
            return 2;
        }

        WordListImportFile? file = JsonSerializer.Deserialize<WordListImportFile>(
            await File.ReadAllTextAsync(args[1]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (file == null || file.FolderPath.Count == 0 || file.Levels.Count == 0)
        {
            Console.Error.WriteLine("File không có FolderPath hoặc Levels");
            return 2;
        }

        // Cột CreatedBy/LastModifiedBy lấy người dùng từ HttpContext: giả lập người dùng đích cho lần chạy này
        IHttpContextAccessor accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "cli"))
        };

        using IServiceScope scope = app.Services.CreateScope();
        IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        if (!await db.DomainUsers.AnyAsync(u => u.Id == userId))
        {
            Console.Error.WriteLine($"Không có người dùng {userId}");
            return 2;
        }

        WordListImporter importer = new(db,
            scope.ServiceProvider.GetRequiredService<IDictionaryLookupService>(),
            scope.ServiceProvider.GetRequiredService<ITranslationService>());
        WordListImportReport report = await importer.RunAsync(userId, file, Console.WriteLine, CancellationToken.None);
        Console.WriteLine(JsonSerializer.Serialize(report));
        return 0;
    }
}
