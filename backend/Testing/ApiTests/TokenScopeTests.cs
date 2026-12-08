using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using LexCore.Auth;
using Microsoft.IdentityModel.Tokens;
using Testing.Fixtures;
using Testing.Services;

namespace Testing.ApiTests;

/// <summary>
/// A token must never reach more than its scopes say, and must never be exchanged for a broader credential.
/// </summary>
[Trait("Category", "Integration")]
public class TokenScopeTests : ApiTestBase
{
    //dev only oauth client, see SeedingData
    private const string OauthClientId = "oidc-debugger";
    private const string OauthRedirectUri = "https://oidcdebugger.com/debug";
    private static readonly string ProjectCode = TestingEnvironmentVariables.ProjectCode;

    private static HttpClient Anonymous => JwtHelper.NoRedirectClient;

    private static void ShouldNotSetACookie(HttpResponseMessage response)
    {
        response.Headers.Contains("Set-Cookie").Should().BeFalse("a narrow token must not be upgraded to a session");
    }

    // --- flex tokens ---

    [Fact]
    public async Task FlexRefreshToken_RefreshIsNotifiedButGetsNoCookie()
    {
        var flexRefreshToken = await JwtHelper.GetFlexRefreshToken(await LoginAs("manager"), ProjectCode);

        var response = await Anonymous.PostAsync($"{BaseUrl}/api/login/refresh?jwt={flexRefreshToken}", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ShouldNotSetACookie(response);
        response.Headers.GetValues(LexAuthConstants.JwtUpdatedHeader).Should().Equal("all");
    }

    [Fact]
    public async Task ProjectToken_RefreshIsNotifiedButGetsNoCookie()
    {
        await LoginAs("manager");
        var projectToken = await GetSendAndReceiveJwt();

        var response = await Anonymous.PostAsync($"{BaseUrl}/api/login/refresh?jwt={projectToken}", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ShouldNotSetACookie(response);
        response.Headers.GetValues(LexAuthConstants.JwtUpdatedHeader).Should().Equal("all");
    }

    [Theory]
    [InlineData("listProjects")]
    [InlineData("listProjectsV2")]
    public async Task ProjectToken_ListingProjectsGetsNoCookie(string endpoint)
    {
        await LoginAs("manager");
        var projectToken = await GetSendAndReceiveJwt();

        var response = await Anonymous.GetAsync($"{BaseUrl}/api/crdt/{endpoint}?jwt={projectToken}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ShouldNotSetACookie(response);
    }

    [Fact]
    public async Task ProjectToken_CanNotCallLfClassic()
    {
        await LoginAs("manager");
        var projectToken = await GetSendAndReceiveJwt();

        var response = await Anonymous.GetAsync($"{BaseUrl}/api/lfclassic/{ProjectCode}/writingSystems?jwt={projectToken}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("block?projectId=")]
    [InlineData("unblock?projectId=")]
    [InlineData("regenerate-snapshot/")]
    public async Task AdminProjectToken_CanNotCallSyncAdminActions(string action)
    {
        await LoginAs("admin");
        var projectToken = await GetSendAndReceiveJwt();
        var url = $"{BaseUrl}/api/fw-lite/sync/{action}{Guid.NewGuid()}";
        url += (url.Contains('?') ? "&" : "?") + $"commitId={Guid.NewGuid()}&jwt={projectToken}";

        var response = await Anonymous.PostAsync(url, null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // --- browser sessions ---

    [Fact]
    public async Task BrowserSession_RefreshGetsANewCookie()
    {
        await LoginAs("manager");

        var response = await HttpClient.PostAsync($"{BaseUrl}/api/login/refresh", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JwtHelper.TryGetJwtFromLoginResponse(response, out var jwt).Should().BeTrue();
        JwtHelper.ToLexAuthUser(jwt!).HasScope(LexboxAuthScope.LexboxApi).Should().BeTrue();
        (await HttpClient.GetAsync($"{BaseUrl}/api/AuthTesting/requires-auth")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // --- oauth ---

    private record OAuthTokens(string AccessToken, string? RefreshToken);

    private static FormUrlEncodedContent Form(params (string Key, string Value)[] values)
    {
        return new FormUrlEncodedContent(values.Select(v => KeyValuePair.Create(v.Key, v.Value)));
    }

    /// <summary>
    /// runs the authorization code flow as the logged in user, accepting the consent form
    /// </summary>
    private async Task<OAuthTokens> AuthorizeWithOAuth(string scope)
    {
        CurrJwt.Should().NotBeNullOrEmpty("we should be logged in already");
        var codeVerifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var codeChallenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        var authorizeResponse = await Anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Post,
            $"{BaseUrl}/api/oauth/open-id-auth")
        {
            Headers = { { "Cookie", $"{LexAuthConstants.AuthCookieName}={CurrJwt}" } },
            Content = Form(
                ("client_id", OauthClientId),
                ("response_type", "code"),
                ("redirect_uri", OauthRedirectUri),
                ("scope", scope),
                ("code_challenge", codeChallenge),
                ("code_challenge_method", "S256"),
                ("submit.accept", "true"))
        });
        authorizeResponse.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = authorizeResponse.Headers.Location;
        location.Should().NotBeNull();
        location!.GetLeftPart(UriPartial.Path).Should().Be(OauthRedirectUri);
        var code = HttpUtility.ParseQueryString(location.Query)["code"];
        code.Should().NotBeNullOrEmpty($"the authorization should succeed, but got {location.Query}");

        return await RequestTokens(
            ("grant_type", "authorization_code"),
            ("code", code!),
            ("code_verifier", codeVerifier),
            ("redirect_uri", OauthRedirectUri),
            ("client_id", OauthClientId));
    }

    private async Task<OAuthTokens> RequestTokens(params (string Key, string Value)[] values)
    {
        var response = await Anonymous.PostAsync($"{BaseUrl}/api/oauth/token", Form(values));
        response.ShouldBeSuccessful();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = json.GetProperty("access_token").GetString();
        accessToken.Should().NotBeNullOrEmpty();
        return new OAuthTokens(accessToken!,
            json.TryGetProperty("refresh_token", out var refreshToken) ? refreshToken.GetString() : null);
    }

    private async Task<HttpResponseMessage> GetWithToken(string path, string accessToken)
    {
        return await Anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/{path}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", accessToken) }
        });
    }

    /// <summary>
    /// access tokens are encrypted, so we ask the server which scopes it sees in the token
    /// </summary>
    private async Task<string[]> ScopesOf(string accessToken)
    {
        var response = await GetWithToken("api/AuthTesting/token-scopes", accessToken);
        response.ShouldBeSuccessful();
        return (await response.Content.ReadFromJsonAsync<string[]>())!;
    }

    private async Task ShouldNotReachTheGeneralApi(string accessToken)
    {
        (await GetWithToken("api/AuthTesting/requires-auth", accessToken)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await GetWithToken("api/user/currentUser", accessToken)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await GetWithToken("api/crdt/listProjectsV2", accessToken)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await GetWithToken($"api/lfclassic/{ProjectCode}/writingSystems", accessToken)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OAuthTokenWithoutScope_HasNoScopesAndCanNotUseTheApi()
    {
        await LoginAs("manager");

        var tokens = await AuthorizeWithOAuth("");

        (await ScopesOf(tokens.AccessToken)).Should().BeEmpty();
        await ShouldNotReachTheGeneralApi(tokens.AccessToken);
    }

    [Fact]
    public async Task OAuthToken_HasExactlyTheGrantedScopes()
    {
        //the login cookie has the lexboxapi scope, that must not end up in the token
        var cookie = await LoginAs("manager");
        JwtHelper.ToLexAuthUser(cookie).Scopes.Should().Equal(LexboxAuthScope.LexboxApi);

        var tokens = await AuthorizeWithOAuth("openid profile offline_access");

        (await ScopesOf(tokens.AccessToken)).Should().BeEquivalentTo("openid", "profile", "offline_access");
        await ShouldNotReachTheGeneralApi(tokens.AccessToken);
    }

    [Fact]
    public async Task OAuthRefreshToken_KeepsTheGrantedScopes()
    {
        await LoginAs("manager");
        var tokens = await AuthorizeWithOAuth("openid profile offline_access");
        tokens.RefreshToken.Should().NotBeNullOrEmpty();

        var refreshed = await RequestTokens(
            ("grant_type", "refresh_token"),
            ("refresh_token", tokens.RefreshToken!),
            ("client_id", OauthClientId));

        refreshed.AccessToken.Should().NotBe(tokens.AccessToken);
        (await ScopesOf(refreshed.AccessToken)).Should().BeEquivalentTo("openid", "profile", "offline_access");
        await ShouldNotReachTheGeneralApi(refreshed.AccessToken);
        //the token is still usable where its scopes allow, and is told to refresh with a header only
        var refresh = await Anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/api/login/refresh")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken) }
        });
        refresh.StatusCode.Should().Be(HttpStatusCode.OK);
        ShouldNotSetACookie(refresh);
    }
}
