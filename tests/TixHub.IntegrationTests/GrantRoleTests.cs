using System.Net;
using System.Net.Http.Json;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class GrantRoleTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private Task<HttpResponseMessage> GrantAsync(Guid userId, string role, string? accessToken) =>
        _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/admin/users/{userId}/roles")
        {
            Content = JsonContent.Create(new { role }),
        }.WithToken(accessToken ?? string.Empty));

    [Fact]
    public async Task Administrator_grants_organizer_and_the_next_sign_in_carries_it()
    {
        var email = Api.NewEmail();
        var userId = await _client.RegisterAsync(email);
        var admin = await _client.AccessTokenAsync(TixHubFactory.AdminEmail, TixHubFactory.AdminPassword);

        var response = await GrantAsync(userId, "Organizer", admin);
        var again = await GrantAsync(userId, "Organizer", admin);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(["Customer", "Organizer"], Api.Roles(await _client.AccessTokenAsync(email)).Order());
    }

    [Fact]
    public async Task Customer_cannot_grant_roles()
    {
        var email = Api.NewEmail();
        var userId = await _client.RegisterAsync(email);
        var customer = await _client.AccessTokenAsync(email);

        var response = await GrantAsync(userId, "Organizer", customer);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("forbidden", (await response.ProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Request_without_a_token_must_sign_in()
    {
        var response = await GrantAsync(Guid.NewGuid(), "Organizer", accessToken: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", (await response.ProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Only_organizer_and_gate_staff_can_be_granted()
    {
        var userId = await _client.RegisterAsync(Api.NewEmail());
        var admin = await _client.AccessTokenAsync(TixHubFactory.AdminEmail, TixHubFactory.AdminPassword);

        var response = await GrantAsync(userId, "Administrator", admin);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", (await response.ProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Granting_to_an_unknown_user_is_not_found()
    {
        var admin = await _client.AccessTokenAsync(TixHubFactory.AdminEmail, TixHubFactory.AdminPassword);

        var response = await GrantAsync(Guid.NewGuid(), "GateStaff", admin);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await response.ProblemAsync()).GetProperty("code").GetString());
    }
}
