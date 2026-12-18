using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TixHub.BuildingBlocks.Http;

namespace TixHub.Identity.GrantRole;

internal sealed record GrantRoleRequest(string Role);

internal static class GrantRoleEndpoint
{
    public static void Map(IEndpointRouteBuilder admin) =>
        admin.MapPost("/users/{userId:guid}/roles", async (Guid userId, GrantRoleRequest request, ISender sender, CancellationToken ct) =>
        {
            var result = await sender.Send(new GrantRoleCommand(userId, request.Role), ct);
            return result.IsSuccess ? Results.NoContent() : result.ToProblem();
        })
        .WithName("GrantRole");
}
