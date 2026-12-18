using System.Net;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class RefreshTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    private async Task<string> SignInAsync()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);
        return (await _client.LoginAsync(email)).RefreshTokenValue();
    }

    [Fact]
    public async Task Refresh_gives_a_new_access_token_and_a_new_refresh_token()
    {
        var first = await SignInAsync();

        var response = await _client.RefreshAsync(first);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(first, response.RefreshTokenValue());
    }

    [Fact]
    public async Task Using_a_refresh_token_twice_ends_every_session_of_that_user()
    {
        var first = await SignInAsync();
        var second = (await _client.RefreshAsync(first)).RefreshTokenValue();

        var reused = await _client.RefreshAsync(first);
        var afterReuse = await _client.RefreshAsync(second);

        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);
        Assert.Equal("refresh_token_invalid", (await reused.ProblemAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    [Fact]
    public async Task Missing_or_unknown_refresh_token_is_refused()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.RefreshAsync(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.RefreshAsync("made-up-token")).StatusCode);
    }
}
