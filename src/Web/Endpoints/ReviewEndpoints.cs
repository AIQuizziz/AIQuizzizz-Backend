using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.Reviews.Settings;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CleanArchitectureBase.Web.Endpoints;

/// <summary>Ôn tập lặp lại ngắt quãng (FSRS): /api/Review</summary>
public class ReviewEndpoints : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        RouteGroupBuilder group = app.MapGroup(this);

        group.MapGet(GetReviewSetting, "Settings");
        group.MapPut(UpdateReviewSetting, "Settings");
    }

    public async Task<Ok<ApiResponse<ReviewSettingDto>>> GetReviewSetting(ISender sender)
    {
        ReviewSettingDto result = await sender.Send(new GetReviewSettingQuery());
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<ReviewSettingDto>>> UpdateReviewSetting([FromBody] UpdateReviewSettingCommand command, ISender sender)
    {
        ReviewSettingDto result = await sender.Send(command);
        return result.ToOk();
    }
}
