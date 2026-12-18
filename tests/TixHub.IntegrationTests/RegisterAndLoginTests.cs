using System.Net;
using System.Net.Http.Json;

namespace TixHub.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class RegisterAndLoginTests(TixHubFactory factory)
{
    private readonly HttpClient _client = factory.NewClient();

    [Fact]
    public async Task Registered_user_can_sign_in_as_a_customer()
    {
        var email = Api.NewEmail();
        var userId = await _client.RegisterAsync(email);

        var response = await _client.LoginAsync(email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("accessToken").GetString()!;
        Assert.Equal(userId.ToString(), Api.TokenPayload(token).GetProperty("sub").GetString());
        Assert.Equal(["Customer"], Api.Roles(token));
    }

    [Fact]
    public async Task Refresh_cookie_cannot_be_read_by_scripts_and_goes_only_to_the_refresh_endpoint()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);

        var cookie = (await _client.LoginAsync(email)).RefreshSetCookie().ToLowerInvariant();

        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/api/auth/refresh", cookie);
    }

    [Fact]
    public async Task Registering_a_taken_email_is_a_conflict()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);

        var response = await _client.PostAsJsonAsync("/api/auth/register", new { email, password = Api.Password, fullName = "Someone" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("email_taken", (await response.ProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Invalid_registration_lists_every_field_error()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new { email = "not-an-email", password = "short", fullName = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ProblemAsync();
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
        var details = problem.GetProperty("details");
        Assert.True(details.TryGetProperty("email", out _));
        Assert.True(details.TryGetProperty("password", out _));
        Assert.True(details.TryGetProperty("fullName", out _));
    }

    [Fact]
    public async Task Wrong_password_is_refused_without_saying_which_part_was_wrong()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);

        var wrongPassword = await _client.LoginAsync(email, "Wrong-Passw0rd");
        var unknownEmail = await _client.LoginAsync(Api.NewEmail());

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal("invalid_credentials", (await wrongPassword.ProblemAsync()).GetProperty("code").GetString());
        Assert.Equal("invalid_credentials", (await unknownEmail.ProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords_even_for_the_right_one()
    {
        var email = Api.NewEmail();
        await _client.RegisterAsync(email);

        HttpResponseMessage last = null!;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            last = await _client.LoginAsync(email, "Wrong-Passw0rd");
        }

        var rightPassword = await _client.LoginAsync(email);

        Assert.Equal("account_locked", (await last.ProblemAsync()).GetProperty("code").GetString());
        Assert.Equal("account_locked", (await rightPassword.ProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Body_that_is_not_json_is_a_bad_request_in_the_standard_shape()
    {
        var response = await _client.PostAsync("/api/auth/login", new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("bad_request", (await response.ProblemAsync()).GetProperty("code").GetString());
    }
}
