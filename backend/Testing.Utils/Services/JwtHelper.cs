using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Web;
using LexCore.Auth;
using Testing.ApiTests;
using Testing.Fixtures;

namespace Testing.Services;

public class JwtHelper
{
    private static readonly SocketsHttpHandler Handler;
    private static readonly HttpClient Client;
    static JwtHelper()
    {
        (Handler, Client) = ApiTestBase.NewHttpClient();
    }

    public static async Task<string> GetJwtForUser(SendReceiveAuth auth)
    {
        var response = await ExecuteLogin(auth, true, Client);
        var jwt = GetJwtFromLoginResponse(response);
        ClearCookies(Handler);
        return jwt;
    }

    public static async Task<string> GetProjectJwtForUser(SendReceiveAuth auth, string projectCode)
    {
        var loginJwt = await GetJwtForUser(auth);
        return await GetProjectJwt(await GetFlexRefreshToken(loginJwt, projectCode), projectCode);
    }

    /// <summary>
    /// exchanges a flex refresh token for a token to send/receive one project, like FLEx does
    /// </summary>
    public static async Task<string> GetProjectJwt(string flexRefreshToken, string projectCode)
    {
        var response = await GetProjectToken(flexRefreshToken, projectCode);
        response.ShouldBeSuccessful();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("projectToken").GetString() ?? throw new NullReferenceException("projectToken was null");
    }

    public static async Task<HttpResponseMessage> GetProjectToken(string jwt, string projectCode)
    {
        return await Client.SendAsync(new(HttpMethod.Get,
            $"{TestingEnvironmentVariables.ServerBaseUrl}/api/integration/getProjectToken?projectCode={projectCode}")
        {
            Headers = { Authorization = new("Bearer", jwt) }
        });
    }

    /// <summary>
    /// Gets the long lived token FLEx uses to request project tokens. Like FLEx, we get it from the
    /// "Open with FLEx" link, so the user must be allowed to send/receive the project.
    /// </summary>
    /// <param name="loginJwt">jwt of a logged in user, see <see cref="GetJwtForUser"/></param>
    /// <param name="projectCode">a project the user can send/receive</param>
    public static async Task<string> GetFlexRefreshToken(string loginJwt, string projectCode)
    {
        var baseUrl = TestingEnvironmentVariables.ServerBaseUrl;
        var gqlResponse = await NoRedirectClient.PostAsJsonAsync($"{baseUrl}/api/graphql?jwt={loginJwt}",
            new { query = $$"""query { projectByCode(code: "{{projectCode}}") { id } }""" });
        gqlResponse.ShouldBeSuccessful();
        var projectId = (await gqlResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").GetProperty("projectByCode").GetProperty("id").GetGuid();

        //redirects to a silfw:// url which carries the tokens
        var response = await NoRedirectClient.GetAsync(
            $"{baseUrl}/api/integration/openWithFlex?projectId={projectId}&jwt={loginJwt}");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = response.Headers.Location;
        location.Should().NotBeNull();
        var flexRefreshToken = HttpUtility.ParseQueryString(location!.Query)["flexRefreshToken"];
        flexRefreshToken.Should().NotBeNullOrEmpty();
        return flexRefreshToken!;
    }

    /// <summary>
    /// no cookies, no retries and does not follow redirects
    /// </summary>
    public static readonly HttpClient NoRedirectClient =
        new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

    public static async Task<HttpResponseMessage> ExecuteLogin(SendReceiveAuth auth,
        bool includeDefaultScope,
        HttpClient httpClient)
    {
        var response = await httpClient.PostAsJsonAsync(
            $"{TestingEnvironmentVariables.ServerBaseUrl}/api/login?defaultScope={includeDefaultScope}",
            new Dictionary<string, object>
            {
                { "password", auth.Password }, { "emailOrUsername", auth.Username }, { "preHashedPassword", false }
            });
        response.ShouldBeSuccessful();
        return response;
    }

    public static string GetJwtFromLoginResponse(HttpResponseMessage response)
    {
        response.ShouldBeSuccessful();
        TryGetJwtFromLoginResponse(response, out var jwt);
        jwt.Should().NotBeNullOrEmpty();
        return jwt;
    }

    public static bool TryGetJwtFromLoginResponse(HttpResponseMessage response, out string? jwt)
    {
        jwt = null;
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            var cookieContainer = new CookieContainer();
            cookieContainer.SetCookies(response.RequestMessage!.RequestUri!, cookies.Single());
            var authCookie = cookieContainer.GetAllCookies()
                .FirstOrDefault(c => c.Name == LexAuthConstants.AuthCookieName);
            jwt = authCookie?.Value;
        }
        return jwt is not null;
    }

    public static void ClearCookies(SocketsHttpHandler httpClientHandler)
    {
        foreach (Cookie cookie in httpClientHandler.CookieContainer.GetAllCookies())
        {
            cookie.Expired = true;
        }
    }

    private static readonly JwtSecurityTokenHandler TokenHandler = new();
    public static LexAuthUser ToLexAuthUser(string jwt)
    {
        var outputJwt = TokenHandler.ReadJwtToken(jwt);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(outputJwt.Claims, "Testing"));
        return LexAuthUser.FromClaimsPrincipal(principal) ?? throw new NullReferenceException("User was null");
    }
}
