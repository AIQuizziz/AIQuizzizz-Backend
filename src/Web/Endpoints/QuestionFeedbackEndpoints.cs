using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.QuestionFeedbacks;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CleanArchitectureBase.Web.Endpoints;

public class QuestionFeedbackEndpoints : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        RouteGroupBuilder group = app.MapGroup(this);

        group.MapPut(UpsertQuestionFeedback, "{questionId}");
        group.MapDelete(DeleteQuestionFeedback, "{questionId}");
        group.MapGet(GetMyQuestionFeedback, "Mine");
        group.MapGet(GetQuestionSetFeedbackSummary, "QuestionSet/{questionSetId}/Summary");
    }

    public async Task<Ok<ApiResponse<QuestionFeedbackDto>>> UpsertQuestionFeedback(
        [FromRoute] Guid questionId,
        [FromBody] UpsertQuestionFeedbackCommand rq,
        ISender sender)
    {
        rq.QuestionId = questionId;
        QuestionFeedbackDto result = await sender.Send(rq);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse>> DeleteQuestionFeedback(
        [FromRoute] Guid questionId,
        ISender sender)
    {
        await sender.Send(new DeleteQuestionFeedbackCommand { QuestionId = questionId });
        return ApiResponse.SuccessResult().ToOk();
    }

    public async Task<Ok<ApiResponse<List<QuestionFeedbackDto>>>> GetMyQuestionFeedback(
        [FromQuery] Guid[]? questionIds,
        ISender sender)
    {
        List<QuestionFeedbackDto> result = await sender.Send(new GetMyQuestionFeedbackQuery
        {
            QuestionIds = (questionIds ?? Array.Empty<Guid>()).ToList()
        });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<List<QuestionFeedbackSummaryDto>>>> GetQuestionSetFeedbackSummary(
        [FromRoute] Guid questionSetId,
        ISender sender)
    {
        List<QuestionFeedbackSummaryDto> result = await sender.Send(
            new GetQuestionSetFeedbackSummaryQuery { QuestionSetId = questionSetId });
        return result.ToOk();
    }
}
