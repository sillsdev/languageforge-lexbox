using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.WebUtilities;
using Testing.ApiTests;
using Testing.Services;

namespace Testing.SyncReverseProxy;

/// <summary>
/// hg requests authenticated the way an OAuth client does it: the access token from lexbox's OAuth server
/// as a Bearer Authorization header.
/// </summary>
[Trait("Category", "Integration")]
public class ProxyHgOAuthTests
{
    //FieldWorks Lite, a seeded public client that may ask for the sendandreceive scope
    private const string ClientId = "becf2856-0690-434b-b192-a4032b72067f";
    private const string RedirectUri = "http://localhost/api/auth/oauth-callback";
    private const string Scopes = "profile openid offline_access sendandreceive";

    //the hg route on the host that issued the token. A token is only valid on the host it was issued on:
    //the OAuth server has no fixed issuer, so each host is its own issuer and the hg hostnames answer
    //a token from the main host with 401 "The issuer associated to the specified token is not valid"
    private readonly string _projectUrl =
        $"{TestingEnvironmentVariables.ServerBaseUrl}/hg/{TestingEnvironmentVariables.ProjectCode}";
    private readonly string _hgHostProjectUrl =
        $"{TestingEnvironmentVariables.StandardHgBaseUrl}/hg/{TestingEnvironmentVariables.ProjectCode}";
    private static readonly HttpClient Client = ApiTestBase.NewHttpClient(useCookies: false, retry: false).Client;

    /// <summary>
    /// Signs in as the user and runs the authorization code flow with PKCE, accepting the consent prompt.
    /// </summary>
    private static async Task<string> GetOAuthAccessToken(string username, string scopes = Scopes)
    {
        var (handler, client) = ApiTestBase.NewHttpClient(TestingEnvironmentVariables.ServerBaseUrl, retry: false);
        //the authorization response is a redirect to the client, the code is in its url
        handler.AllowAutoRedirect = false;
        await JwtHelper.ExecuteLogin(new SendReceiveAuth(username, TestData.Password), true, client);

        var codeVerifier = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var codeChallenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        var authorizeResponse = await client.PostAsync("api/oauth/open-id-auth",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["redirect_uri"] = RedirectUri,
                ["response_type"] = "code",
                ["scope"] = scopes,
                ["code_challenge"] = codeChallenge,
                ["code_challenge_method"] = "S256",
                ["submit.accept"] = "true",
            }));
        var redirect = authorizeResponse.Headers.Location;
        redirect.Should().NotBeNull(
            $"the authorization response should redirect to the client, but was {(int)authorizeResponse.StatusCode}: {await authorizeResponse.Content.ReadAsStringAsync()}");
        var code = HttpUtility.ParseQueryString(redirect.Query)["code"];
        code.Should().NotBeNullOrEmpty($"the redirect should carry an authorization code: {redirect}");

        var tokenResponse = await client.PostAsync("api/oauth/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = ClientId,
                ["redirect_uri"] = RedirectUri,
                ["code"] = code,
                ["code_verifier"] = codeVerifier,
            }));
        tokenResponse.StatusCode.Should().Be(HttpStatusCode.OK, await tokenResponse.Content.ReadAsStringAsync());
        var accessToken = (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("access_token").GetString();
        accessToken.Should().NotBeNullOrEmpty();
        return accessToken;
    }

    private static HttpRequestMessage HgRequest(string url, string accessToken, string? hgArgs = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        //not validated, so the tests can send tokens and headers no well-behaved client would
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");
        if (hgArgs is not null) request.Headers.Add("x-hgarg-1", hgArgs);
        return request;
    }

    [Theory]
    [InlineData("manager")]
    [InlineData("editor")]
    public async Task ManagerOrEditor_CanReadRepo(string user)
    {
        var accessToken = await GetOAuthAccessToken(user);

        var response = await Client.SendAsync(HgRequest($"{_projectUrl}?cmd=capabilities", accessToken));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("getbundle");
    }

    [Fact]
    public async Task Manager_CanClone()
    {
        var accessToken = await GetOAuthAccessToken("manager");

        var batchResponse = await Client.SendAsync(
            HgRequest($"{_projectUrl}?cmd=batch", accessToken, "cmds=heads+%3Bknown+nodes%3D"));
        batchResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var batchBody = await batchResponse.Content.ReadAsStringAsync();
        batchBody.Should().EndWith(";");
        var heads = batchBody.Split('\n')[^2];

        var bundleResponse = await Client.SendAsync(
            HgRequest($"{_projectUrl}?cmd=getbundle", accessToken,
                $"common=0000000000000000000000000000000000000000&heads={heads}"),
            HttpCompletionOption.ResponseHeadersRead);
        bundleResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var bundle = await bundleResponse.Content.ReadAsByteArrayAsync();
        bundle.Should().NotBeEmpty();
    }

    [Fact]
    public async Task NonMember_IsRefused()
    {
        var accessToken = await GetOAuthAccessToken("user");

        var response = await Client.SendAsync(HgRequest($"{_projectUrl}?cmd=capabilities", accessToken));

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TokenWithoutSendAndReceiveScope_IsRefused()
    {
        var accessToken = await GetOAuthAccessToken("manager", "profile openid");

        var response = await Client.SendAsync(HgRequest($"{_projectUrl}?cmd=capabilities", accessToken));

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Theory]
    //shaped like a JWT, with characters that aren't base64, this used to be a 500
    [InlineData("Bearer aaa.bbb-ccc.ddd_eee")]
    [InlineData("Bearer nonsense")]
    [InlineData("Bearer")]
    [InlineData("Basic")]
    [InlineData("Basic not_base64!")]
    [InlineData("Basic bm8gY29sb24=")] //"no colon"
    [InlineData("Basic Og==")] //":"
    [InlineData("Basic YTpiOmM=")] //"a:b:c"
    [InlineData("Basic YmVhcmVyOmFhYS5iYmItY2NjLmRkZF9lZWU=")] //"bearer:aaa.bbb-ccc.ddd_eee", an invalid JWT over Basic
    [InlineData("Negotiate abc")]
    [InlineData("nonsense")]
    public async Task InvalidAuthorizationHeader_IsUnauthorized(string authorization)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{_hgHostProjectUrl}?cmd=capabilities");
        request.Headers.TryAddWithoutValidation("Authorization", authorization);

        var response = await Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        //the Basic realm part is required by the HG client, otherwise it won't request again with a basic auth header
        response.Headers.WwwAuthenticate.ToString().Should().Contain("Basic realm=\"");
    }
}
