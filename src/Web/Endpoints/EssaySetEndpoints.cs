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
}
