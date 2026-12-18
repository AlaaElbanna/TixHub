using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class SearchUsersTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private Task<HttpResponseMessage> SearchAsync(string email, string accessToken) =>
        _client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/admin/users?email={Uri.EscapeDataString(email)}")
            .WithToken(accessToken));

    [Fact]
    public async Task Administrator_finds_a_user_by_part_of_the_email_with_their_roles()
    {
        var email = Api.NewEmail();
        var userId = await _client.RegisterAsync(email);
        var admin = await _client.AccessTokenAsync(TixHubFactory.AdminEmail, TixHubFactory.AdminPassword);

        var response = await SearchAsync(email[..12], admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("users").EnumerateArray());
        Assert.Equal(userId, user.GetProperty("id").GetGuid());
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.Equal(["Customer"], user.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task Customer_cannot_search_users()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);

        var response = await SearchAsync(email, await _client.AccessTokenAsync(email));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Search_needs_at_least_two_characters()
    {
        var admin = await _client.AccessTokenAsync(TixHubFactory.AdminEmail, TixHubFactory.AdminPassword);

        var response = await SearchAsync("a", admin);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.ProblemAsync()).GetProperty("details").TryGetProperty("email", out _));
    }
}
