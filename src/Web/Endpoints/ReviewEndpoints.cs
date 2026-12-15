using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.Reviews.Commands;
using CleanArchitectureBase.Application.Reviews.Flags;
using CleanArchitectureBase.Application.Reviews.Limits;
using CleanArchitectureBase.Application.Reviews.Queries;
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
        group.MapGet(GetReviewLimit, "Limits");
        group.MapPut(UpdateReviewLimit, "Limits");
        group.MapGet(GetReviewFlags, "Flags");
        group.MapPut(UpdateReviewFlags, "Flags");
        group.MapPost(GetReviewCounts, "Counts");
        group.MapGet(GetReviewDueSummary, "Due");
        group.MapGet(GetReviewSession, "Session");
        group.MapPost(SubmitReview, "Answer");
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

    public async Task<Ok<ApiResponse<ReviewLimitDto>>> GetReviewLimit(ISender sender,
        [FromQuery] Guid? folderId = null, [FromQuery] Guid? questionSetId = null)
    {
        ReviewLimitDto result = await sender.Send(new GetReviewLimitQuery { FolderId = folderId, QuestionSetId = questionSetId });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<ReviewLimitDto>>> UpdateReviewLimit([FromBody] UpdateReviewLimitCommand command, ISender sender)
    {
        ReviewLimitDto result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<List<ReviewFlagDto>>>> GetReviewFlags(ISender sender, [FromQuery] Guid questionSetId)
    {
        List<ReviewFlagDto> result = await sender.Send(new GetReviewFlagsQuery { QuestionSetId = questionSetId });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<List<ReviewFlagDto>>>> UpdateReviewFlags([FromBody] UpdateReviewFlagsCommand command, ISender sender)
    {
        List<ReviewFlagDto> result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<ReviewCountsDto>>> GetReviewCounts([FromBody] GetReviewCountsQuery query, ISender sender)
    {
        ReviewCountsDto result = await sender.Send(query);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<ReviewDueSummaryDto>>> GetReviewDueSummary(ISender sender)
    {
        ReviewDueSummaryDto result = await sender.Send(new GetReviewDueSummaryQuery());
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<ReviewSessionDto>>> GetReviewSession(ISender sender,
        [FromQuery] string? scope = null, [FromQuery] Guid? id = null)
    {
        ReviewSessionDto result = await sender.Send(new GetReviewSessionQuery { Scope = scope, Id = id });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<ReviewCardStateDto>>> SubmitReview([FromBody] SubmitReviewCommand command, ISender sender)
    {
        ReviewCardStateDto result = await sender.Send(command);
        return result.ToOk();
    }
}
