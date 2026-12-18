using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TixHub.BuildingBlocks.Http;

namespace TixHub.Identity.SearchUsers;

internal static class SearchUsersEndpoint
{
    public static void Map(IEndpointRouteBuilder admin) =>
        admin.MapGet("/users", async (string? email, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new SearchUsersQuery(email), ct);
            return result.IsSuccess ? Results.Ok(result.Value) : result.ToProblem();
        })
        .WithName("SearchUsers");
}
