using CleanArchitectureBase.Application;
using CleanArchitectureBase.Infrastructure;
using CleanArchitectureBase.Infrastructure.Data;
using CleanArchitectureBase.Web;
using CleanArchitectureBase.Web.Attributes;
using Hangfire;
using Hangfire.PostgreSql;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Common.Settings;
using CleanArchitectureBase.Application.MediaFiles.Dtos;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.MediaFiles.Services;
using Microsoft.Extensions.Options;


var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
   
    //Đây là thời gian tối đa Kestrel chờ client gửi toàn bộ request headers
    options.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(1);    
});

DotNetEnv.Env.Load("../../.env");
builder.Configuration.AddEnvironmentVariables();
// Add services to the container.
builder.Services.AddKeyVaultIfConfigured(builder.Configuration);

builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddWebServices();
builder.Services.AddScoped<PaymentAuthEndpointFilter>();

builder.Services.AddHangfire(configuration => configuration
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options =>
    {
        options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("DefaultConnection"));
    }));

builder.Services.AddHangfireServer();


var app = builder.Build();

// Presigned URL cho media (mapper DTO là static nên gán signer 1 lần ở đây)
{
    var mediaSettings = app.Services.GetRequiredService<IOptions<MediaSettings>>().Value;
    MediaKeys.Signer = app.Services.GetRequiredService<IMediaUrlSigner>();
    MediaKeys.ImageTtl = TimeSpan.FromMinutes(mediaSettings.ImageUrlTtlMinutes);
    MediaKeys.VideoTtl = TimeSpan.FromMinutes(mediaSettings.VideoUrlTtlMinutes);
}

// Lệnh chạy một lần (không khởi động web): import-wordlist (danh sách từ thành bộ thẻ), import-questions (JSON câu hỏi thành một bộ)
if (args.Length > 0 && args[0] == CleanArchitectureBase.Web.Infrastructure.WordListImportCommand.Name)
{
    return await CleanArchitectureBase.Web.Infrastructure.WordListImportCommand.RunAsync(app, args);
}
if (args.Length > 0 && args[0] == CleanArchitectureBase.Web.Infrastructure.QuestionJsonImportCommand.Name)
{
    return await CleanArchitectureBase.Web.Infrastructure.QuestionJsonImportCommand.RunAsync(app, args);
}

// Configure the HTTP request pipeline.
// Production: bật RUN_MIGRATIONS=true để tự migrate + seed khi khởi động
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("RUN_MIGRATIONS"))
{
    await app.InitialiseDatabaseAsync();
}
else
{
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    // app.UseHsts();
}

app.UseHealthChecks("/health");
// app.UseHttpsRedirection();

// CORS MIDDLEWARE
// if (app.Environment.IsDevelopment())
//     app.UseCors("AllowAll");
// else
    app.UseCors("AllowSpecificOrigins");


// URL media ký theo địa chỉ trình duyệt đang dùng (IP hay tên miền qua Caddy): chọn theo Host trong danh sách cấu hình
{
    var mediaOrigins = app.Services.GetRequiredService<CleanArchitectureBase.Infrastructure.MediaStorage.MediaPublicOrigins>();
    app.Use(async (context, next) =>
    {
        MediaRequestOrigin.Current = mediaOrigins.Resolve(context.Request.Host.Value);
        await next(context);
    });
}

app.UseStaticFiles();
app.UseAuthentication();
app.UseMiddleware<CleanArchitectureBase.Web.Infrastructure.UserStatusMiddleware>();
app.UseRateLimiter();
app.UseHangfireDashboard("/hangfire");

app.UseSwaggerUi(settings =>
{
    settings.Path = "/api";
    settings.DocumentPath = "/api/specification.json";
    settings.DocExpansion = "list"; //none/list/full
});


app.MapControllerRoute(
    name: "default",
    pattern: "{controller}/{action=Index}/{id?}");

app.UseExceptionHandler(options => { });    

app.Map("/", () => Results.Redirect("/api"));


app.MapEndpoints();

// Job kiểm duyệt ảnh (quét ảnh Pending bị sót) + rà soát vi phạm hằng ngày (gỡ strike hết hạn, auto-ban)
{
    var moderation = app.Services.GetRequiredService<IOptions<ModerationSettings>>().Value;
    var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
    recurringJobs.AddOrUpdate<IModerationService>("media-moderation-sweep", s => s.SweepPendingAsync(), moderation.SweepCron);
    recurringJobs.AddOrUpdate<IModerationService>("violation-daily-review", s => s.DailyReviewAsync(), moderation.DailyReviewCron);
}

// Ảnh JPEG cũ: URL vẫn ký img/<id>.jpg cho tới khi được chuyển sang WebP (không có khoảng ảnh vỡ sau deploy)
int legacyJpegCount;
using (IServiceScope scope = app.Services.CreateScope())
{
    legacyJpegCount = await scope.ServiceProvider.GetRequiredService<ILegacyImageConverter>()
        .LoadLegacyKeysAsync(CancellationToken.None);
    // Bộ thẻ theo kỳ của extension tạo trước khi có thư mục "Flashcards (Extension)" (chạy lại vô hại)
    int extensionSetsFiled = await CleanArchitectureBase.Application.Extension.ExtensionFolder.BackfillAsync(
        scope.ServiceProvider.GetRequiredService<IApplicationDbContext>(), CancellationToken.None);
    if (extensionSetsFiled > 0)
    {
        app.Logger.LogInformation("Đã đưa {Count} bộ thẻ theo kỳ vào thư mục extension", extensionSetsFiled);
    }
}

// Chuyển ảnh JPEG cũ sang WebP khi còn ảnh JPEG (Media__ConvertLegacyJpegOnStartup, chạy lại vô hại).
// Lỗi tạm thời (media-ai chưa nạp xong model) -> job ném lỗi, Hangfire tự thử lại
if (legacyJpegCount > 0 && app.Services.GetRequiredService<IOptions<MediaSettings>>().Value.ConvertLegacyJpegOnStartup)
{
    app.Services.GetRequiredService<IBackgroundJobClient>()
        .Enqueue<ILegacyImageConverter>(c => c.ConvertAllAsync(CancellationToken.None));
}

app.Run();
return 0;


public partial class Program
{
}
