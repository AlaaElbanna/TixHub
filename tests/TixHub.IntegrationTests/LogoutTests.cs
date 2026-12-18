using System.Net;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class LogoutTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    [Fact]
    public async Task After_logout_the_refresh_token_no_longer_works_and_the_cookie_is_cleared()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);
        var refreshToken = (await _client.LoginAsync(email)).RefreshTokenValue();

        var logout = await _client.LogoutAsync(refreshToken);
        var refresh = await _client.RefreshAsync(refreshToken);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains("expires=thu, 01 jan 1970", logout.RefreshSetCookie().ToLowerInvariant());
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Logout_without_a_session_still_succeeds()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await _client.LogoutAsync(null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.LogoutAsync("made-up-token")).StatusCode);
    }
}
