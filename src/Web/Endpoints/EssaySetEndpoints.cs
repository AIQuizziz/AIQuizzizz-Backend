using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.EssaySets.Commands;
using CleanArchitectureBase.Application.EssaySets.Dtos;
using CleanArchitectureBase.Application.EssaySets.Queries;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace CleanArchitectureBase.Web.Endpoints;

/// <summary>Bộ câu hỏi tự luận: /api/EssaySet</summary>
public class EssaySetEndpoints : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        RouteGroupBuilder group = app.MapGroup(this);

        group.MapGet(SearchPublicEssaySets, "Public");
        group.MapGet(SearchMyEssaySets, "Mine");
        group.MapPost(CreateEssaySet);
        group.MapPut(UpdateEssaySet, "{essaySetId}");
        group.MapDelete(DeleteEssaySet, "{essaySetId}");
        group.MapGet(GetEssaySetDetail, "{essaySetId}");

        group.MapPost(CreateEssayQuestion, "{essaySetId}/Questions");
        group.MapPut(ReorderEssayQuestions, "{essaySetId}/Questions/Order");
        group.MapPut(UpdateEssayQuestion, "{essaySetId}/Questions/{questionId}");
        group.MapDelete(DeleteEssayQuestion, "{essaySetId}/Questions/{questionId}");

        group.MapGet(GetEssayAnswers, "{essaySetId}/Questions/{questionId}/Answers");
        group.MapPost(CreateMyEssayAnswer, "{essaySetId}/Questions/{questionId}/Answers/Mine");
        group.MapPut(UpdateMyEssayAnswer, "{essaySetId}/Questions/{questionId}/Answers/Mine");
        group.MapDelete(DeleteMyEssayAnswer, "{essaySetId}/Questions/{questionId}/Answers/Mine");
    }

    public async Task<Ok<ApiResponse<PaginatedList<EssaySetListItemDto>>>> SearchPublicEssaySets(ISender sender,
        [FromQuery] string? keyword = null, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20)
    {
        PaginatedList<EssaySetListItemDto> result = await sender.Send(new SearchEssaySetsQuery
        {
            Scope = EssaySetScope.Public, Keyword = keyword, PageNumber = pageNumber, PageSize = pageSize
        });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<PaginatedList<EssaySetListItemDto>>>> SearchMyEssaySets(ISender sender,
        [FromQuery] string? keyword = null, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20)
    {
        PaginatedList<EssaySetListItemDto> result = await sender.Send(new SearchEssaySetsQuery
        {
            Scope = EssaySetScope.Mine, Keyword = keyword, PageNumber = pageNumber, PageSize = pageSize
        });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Guid>>> CreateEssaySet([FromBody] CreateEssaySetCommand command, ISender sender)
    {
        Guid result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Guid>>> UpdateEssaySet([FromRoute] Guid essaySetId,
        [FromBody] UpdateEssaySetCommand command, ISender sender)
    {
        command.EssaySetId = essaySetId;
        Guid result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Guid>>> DeleteEssaySet([FromRoute] Guid essaySetId, ISender sender)
    {
        Guid result = await sender.Send(new DeleteEssaySetCommand { EssaySetId = essaySetId });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<EssaySetDetailDto>>> GetEssaySetDetail([FromRoute] Guid essaySetId, ISender sender)
    {
        EssaySetDetailDto result = await sender.Send(new GetEssaySetDetailQuery { EssaySetId = essaySetId });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Guid>>> CreateEssayQuestion([FromRoute] Guid essaySetId,
        [FromBody] CreateEssayQuestionCommand command, ISender sender)
    {
        command.EssaySetId = essaySetId;
        Guid result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Guid>>> UpdateEssayQuestion([FromRoute] Guid essaySetId, [FromRoute] Guid questionId,
        [FromBody] UpdateEssayQuestionCommand command, ISender sender)
    {
        command.EssaySetId = essaySetId;
        command.QuestionId = questionId;
        Guid result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Guid>>> DeleteEssayQuestion([FromRoute] Guid essaySetId, [FromRoute] Guid questionId,
        ISender sender)
    {
        Guid result = await sender.Send(new DeleteEssayQuestionCommand { EssaySetId = essaySetId, QuestionId = questionId });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Unit>>> ReorderEssayQuestions([FromRoute] Guid essaySetId,
        [FromBody] ReorderEssayQuestionsCommand command, ISender sender)
    {
        command.EssaySetId = essaySetId;
        Unit result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<EssayAnswerPageDto>>> GetEssayAnswers([FromRoute] Guid essaySetId,
        [FromRoute] Guid questionId, ISender sender, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20)
    {
        EssayAnswerPageDto result = await sender.Send(new GetEssayAnswersQuery
        {
            EssaySetId = essaySetId, QuestionId = questionId, PageNumber = pageNumber, PageSize = pageSize
        });
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Unit>>> CreateMyEssayAnswer([FromRoute] Guid essaySetId, [FromRoute] Guid questionId,
        [FromBody] CreateMyEssayAnswerCommand command, ISender sender)
    {
        command.EssaySetId = essaySetId;
        command.QuestionId = questionId;
        Unit result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Unit>>> UpdateMyEssayAnswer([FromRoute] Guid essaySetId, [FromRoute] Guid questionId,
        [FromBody] UpdateMyEssayAnswerCommand command, ISender sender)
    {
        command.EssaySetId = essaySetId;
        command.QuestionId = questionId;
        Unit result = await sender.Send(command);
        return result.ToOk();
    }

    public async Task<Ok<ApiResponse<Unit>>> DeleteMyEssayAnswer([FromRoute] Guid essaySetId, [FromRoute] Guid questionId,
        ISender sender)
    {
        Unit result = await sender.Send(new DeleteMyEssayAnswerCommand { EssaySetId = essaySetId, QuestionId = questionId });
        return result.ToOk();
    }
}
