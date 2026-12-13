using System.Security.Claims;
using CleanArchitectureBase.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CleanArchitectureBase.Web.Infrastructure;

/// <summary>Lệnh chạy một lần (không có request HTTP): giả lập người dùng đích để IUser, [Authorize] và cột CreatedBy/LastModifiedBy chạy như khi người đó gọi API.</summary>
public static class CliUser
{
    public static async Task<bool> ImpersonateAsync(WebApplication app, Guid userId)
    {
        IHttpContextAccessor accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "cli"))
        };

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
