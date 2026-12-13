using System.Security.Claims;
using CleanArchitectureBase.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CleanArchitectureBase.Web.Infrastructure;

/// <summary>Lệnh chạy một lần (không có request HTTP): giả lập người dùng đích để IUser, [Authorize] và cột CreatedBy/LastModifiedBy chạy như khi người đó gọi API.</summary>
public static class CliUser
{
    /// <summary>
    /// Phải là hàm đồng bộ: HttpContextAccessor giữ HttpContext trong AsyncLocal, nên đặt nó bên trong một hàm async
    /// thì giá trị mất khi hàm trả về và người gọi chạy như chưa đăng nhập.
    /// </summary>
    public static void Impersonate(WebApplication app, Guid userId)
    {
        IHttpContextAccessor accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "cli"))
        };
    }

    public static async Task<bool> ExistsAsync(WebApplication app, Guid userId)
    {
        using IServiceScope scope = app.Services.CreateScope();
        IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        if (await db.DomainUsers.AnyAsync(u => u.Id == userId))
        {
            return true;
        }
        Console.Error.WriteLine($"Không có người dùng {userId}");
        return false;
    }
}
