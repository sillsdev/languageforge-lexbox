using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LexCore.Auth;
using FluentAssertions;
using Testing.Services;

namespace Testing.ApiTests;

[Trait("Category", "Integration")]
public class FlexJwtTests : ApiTestBase
{
    private async Task<string> GetFlexJwt()
    {
        return await JwtHelper.GetFlexRefreshToken(await GetLoginJwt(), TestingEnvironmentVariables.ProjectCode);
    }

    private async Task<string> GetLoginJwt()
    {
        return await JwtHelper.GetJwtForUser(new SendReceiveAuth("manager",
            TestingEnvironmentVariables.DefaultPassword));
    }

    private LexAuthUser ParseUserToken(string jwt)
    {
        return JwtHelper.ToLexAuthUser(jwt);
    }

    [Fact]
    public async Task CanGetProjectSpecificToken()
    {
        var flexJwt = await GetFlexJwt();
        ParseUserToken(flexJwt).Scopes.Should().Equal(LexboxAuthScope.SendAndReceiveRefresh);
        var response = await JwtHelper.GetProjectToken(flexJwt, TestingEnvironmentVariables.ProjectCode);
        response.EnsureSuccessStatusCode();
        //intentionally not using the RefreshResponse class to make sure this test still fails if properties are renamed
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var projectToken = json.GetProperty("projectToken").GetString();
        projectToken.Should().NotBeNullOrEmpty();
        var user = ParseUserToken(projectToken);
        user.Projects.Should().ContainSingle();
        user.Scopes.Should().Contain(LexboxAuthScope.SendAndReceive);

        var flexToken = json.GetProperty("flexToken").GetString();
        flexToken.Should().NotBeNullOrEmpty();
        var flexUser = ParseUserToken(flexToken);
        flexUser.Projects.Should().BeEmpty();
        flexUser.Scopes.Should().Contain(LexboxAuthScope.SendAndReceiveRefresh);

        json.GetProperty("projectTokenExpiresAt").GetDateTime().Should().NotBe(default);
        json.GetProperty("flexTokenExpiresAt").GetDateTime().Should().NotBe(default);
    }

    [Fact]
    public async Task LoginJwtCanNotGetProjectToken()
    {
        var response = await JwtHelper.GetProjectToken(await GetLoginJwt(), TestingEnvironmentVariables.ProjectCode);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ProjectTokenCanNotGetProjectToken()
    {
        var projectToken = await JwtHelper.GetProjectJwt(await GetFlexJwt(), TestingEnvironmentVariables.ProjectCode);
        var response = await JwtHelper.GetProjectToken(projectToken, TestingEnvironmentVariables.ProjectCode);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
