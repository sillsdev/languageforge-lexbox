using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using LexBoxApi.Auth;
using LexBoxApi.Services;
using LexCore;
using LexCore.Analytics;
using LexCore.Auth;
using LexCore.Entities;
using LexCore.ServiceInterfaces;
using LexSyncReverseProxy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using OpenIddict.Validation.AspNetCore;

namespace Testing.SyncReverseProxy;

/// <summary>
/// Runs the hg proxy routes with lexbox's real auth setup (<see cref="AuthKernel.AddLexBoxAuth"/>: schemes, scheme
/// selection, policies, requirement handlers and <see cref="PermissionService"/>) in front of a fake hg server.
/// OpenIddict needs the database, so its token validation is replaced by <see cref="FakeOAuthHandler"/>;
/// a token issued by the real OAuth server is covered by <see cref="ProxyHgOAuthTests"/>.
/// </summary>
public class HgProxyAuthTests : IAsyncLifetime
{
    private const string ProjectCode = "test-flex";
    private const string Password = "pass";
    private const string DefaultOAuthScopes = "openid profile email offline_access sendandreceive";
    private const string UpstreamBody = "fake hg response";
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly JwtOptions JwtOptions = JwtOptions.TestingOptions;

    private static readonly LexAuthUser Manager = NewUser("manager", ProjectRole.Manager);
    private static readonly LexAuthUser Editor = NewUser("editor", ProjectRole.Editor);
    private static readonly LexAuthUser Observer = NewUser("observer", ProjectRole.Observer);
    private static readonly LexAuthUser NonMember = NewUser("non-member", null);

    private static readonly Dictionary<string, LexAuthUser> Users =
        new[] { Manager, Editor, Observer, NonMember }.ToDictionary(u => u.Username!);

    private readonly FakeHgServer _hgServer = new();
    private readonly HttpClient _client = new();
    private WebApplication _app = null!;

    private static LexAuthUser NewUser(string username, ProjectRole? role)
    {
        return new LexAuthUser
        {
            Id = Guid.NewGuid(),
            Email = $"{username}@test.com",
            Username = username,
            Name = username,
            Role = UserRole.user,
            Locale = "en",
            Projects = role is null ? [] : [new AuthUserProject(role.Value, ProjectId)]
        };
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Jwt:Secret"] = JwtOptions.Secret,
            ["Authentication:Jwt:Lifetime"] = JwtOptions.Lifetime.ToString(),
            ["Authentication:Jwt:RefreshLifetime"] = JwtOptions.RefreshLifetime.ToString(),
            ["Authentication:Jwt:EmailJwtLifetime"] = JwtOptions.EmailJwtLifetime.ToString(),
            ["Authentication:Jwt:SendReceiveJwtLifetime"] = JwtOptions.SendReceiveJwtLifetime.ToString(),
            ["Authentication:Jwt:SendReceiveRefreshJwtLifetime"] = JwtOptions.SendReceiveRefreshJwtLifetime.ToString(),
            //the auth middleware asks every remote scheme whether the request is its callback
            ["Authentication:Google:ClientId"] = "test",
            ["Authentication:Google:ClientSecret"] = "test",
            //keeps AddLexBoxAuth from registering OpenIddict, which needs the database
            ["Authentication:OpenId:Enable"] = "false",
        });
        var services = builder.Services;
        AuthKernel.AddLexBoxAuth(services, builder.Configuration, builder.Environment);
        //what the app sees when OpenId is on: Bearer requests go to the OpenIddict validation scheme
        services.Configure<OpenIdOptions>(options => options.Enable = true);
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, FakeOAuthHandler>(
            OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme, null);

        services.AddSingleton(new HttpMessageInvoker(_hgServer));
        services.AddSyncProxy();
        services.AddScoped<LoggedInContext>();
        services.AddScoped<IPermissionService, PermissionService>();
        //only the project code lookup is used, and it's answered from the cache
        services.AddScoped(provider => new ProjectService(null!, null!, null!,
            provider.GetRequiredService<IMemoryCache>(), null!, null!));
        services.AddSingleton(Mock.Of<ILexboxAnalyticsService>());

        var lexProxyService = new Mock<ILexProxyService>();
        lexProxyService.Setup(s => s.GetDestinationPrefix(It.IsAny<HgType>()))
            .Returns(new RequestInfo("http://fake-hg/"));
        lexProxyService.Setup(s => s.Login(It.IsAny<LoginRequest>()))
            .ReturnsAsync((LoginRequest login) => login.Password == Password
                ? Users.GetValueOrDefault(login.EmailOrUsername)
                : null);
        services.AddSingleton(lexProxyService.Object);
        var sendReceiveService = new Mock<ISendReceiveService>();
        sendReceiveService.Setup(s => s.BeginSendReceive(It.IsAny<string>()))
            .ReturnsAsync(Mock.Of<IDisposable>());
        services.AddSingleton(sendReceiveService.Object);

        _app = builder.Build();
        _app.Services.GetRequiredService<IMemoryCache>().Set($"ProjectIdForCode:{ProjectCode}", (Guid?)ProjectId);
        //same order as LexBoxApi's Program.cs, and no exception handler: an exception is a 500
        _app.UseRouting();
        _app.UseResumableStatusHack();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapSyncProxy(AuthKernel.DefaultScheme);
        await _app.StartAsync();
        _client.BaseAddress = new Uri(_app.Urls.Single());
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private async Task<HttpResponseMessage> HgRequest(string? authorization,
        string path = $"/hg/{ProjectCode}?cmd=capabilities")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (authorization is not null) request.Headers.TryAddWithoutValidation("Authorization", authorization);
        return await _client.SendAsync(request);
    }

    private static string OAuthToken(LexAuthUser user, string scopes = DefaultOAuthScopes)
    {
        return FakeOAuthHandler.IssueToken(user, scopes);
    }

    private static string Basic(string username, string password)
    {
        return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
    }

    private async Task ShouldBeServed(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be(UpstreamBody);
        var forwarded = _hgServer.Requests.Should().ContainSingle().Subject;
        forwarded.RequestUri!.AbsolutePath.Should().Be($"/{ProjectCode[0]}/{ProjectCode}");
        //the caller's credentials are for lexbox, not for hg
        forwarded.Headers.Contains("Authorization").Should().BeFalse();
    }

    private void ShouldBeRefused(HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.Should().Be(expected);
        _hgServer.Requests.Should().BeEmpty();
        //the Basic realm part is required by the HG client, otherwise it won't request again with a basic auth header
        response.Headers.WwwAuthenticate.ToString().Should().Contain("Basic realm=\"");
    }

    public static TheoryData<string> SyncRoles => new() { "manager", "editor" };

    [Theory]
    [MemberData(nameof(SyncRoles))]
    public async Task OAuthBearerToken_OfManagerOrEditor_IsServed(string username)
    {
        var response = await HgRequest($"Bearer {OAuthToken(Users[username])}");

        await ShouldBeServed(response);
    }

    [Theory]
    [InlineData($"/{ProjectCode}?cmd=capabilities")]
    [InlineData($"/hg/{ProjectCode}?cmd=getbundle")]
    public async Task OAuthBearerToken_IsServedOnEveryHgWebRoute(string path)
    {
        var response = await HgRequest($"Bearer {OAuthToken(Manager)}", path);

        await ShouldBeServed(response);
    }

    [Theory]
    [InlineData("non-member")]
    [InlineData("observer")]
    public async Task OAuthBearerToken_OfUserWhoCantSync_IsForbidden(string username)
    {
        var response = await HgRequest($"Bearer {OAuthToken(Users[username])}");

        ShouldBeRefused(response, HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("openid profile email offline_access")]
    [InlineData("openid sendandreceiverefresh")]
    [InlineData("openid lexiconread lexiconwrite")]
    public async Task OAuthBearerToken_WithoutSendAndReceiveScope_IsForbidden(string scopes)
    {
        var response = await HgRequest($"Bearer {OAuthToken(Manager, scopes)}");

        ShouldBeRefused(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OAuthBearerToken_OfNonMember_IsUnauthorizedOnResumable()
    {
        //a 403 makes the resumable client retry forever, see UseResumableStatusHack
        var response = await HgRequest($"Bearer {OAuthToken(NonMember)}", $"/api/v03/isAvailable?repoId={ProjectCode}");

        ShouldBeRefused(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    //a JWT has characters that aren't base64, this one used to be a 500
    [InlineData("Bearer aaa.bbb-ccc.ddd_eee")]
    [InlineData("Bearer nonsense")]
    [InlineData("Bearer")]
    [InlineData("Basic")]
    [InlineData("Basic not_base64!")]
    [InlineData("Basic bm8gY29sb24=")] //"no colon"
    [InlineData("Basic Og==")] //":"
    [InlineData("Basic YTpiOmM=")] //"a:b:c"
    [InlineData("Negotiate abc")]
    [InlineData("nonsense")]
    [InlineData("a, b")]
    public async Task InvalidAuthorizationHeader_IsUnauthorized(string authorization)
    {
        var response = await HgRequest(authorization);

        ShouldBeRefused(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task NoAuthorizationHeader_IsUnauthorized()
    {
        var response = await HgRequest(null);

        ShouldBeRefused(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(SyncRoles))]
    public async Task BasicAuth_OfManagerOrEditor_IsServed(string username)
    {
        var response = await HgRequest(Basic(username, Password));

        await ShouldBeServed(response);
    }

    [Fact]
    public async Task BasicAuth_WithLowercaseScheme_IsServed()
    {
        var response = await HgRequest(Basic("manager", Password).Replace("Basic", "basic"));

        await ShouldBeServed(response);
    }

    [Fact]
    public async Task BasicAuth_WithWrongPassword_IsUnauthorized()
    {
        var response = await HgRequest(Basic("manager", "not the password"));

        ShouldBeRefused(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task BasicAuth_OfNonMember_IsForbidden()
    {
        var response = await HgRequest(Basic("non-member", Password));

        ShouldBeRefused(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SendReceiveJwtOverBasicAuth_IsServed()
    {
        //what FLEx sends: the project token from api/integration/getProjectToken as the password of user "bearer"
        var jwt = new LexAuthService(Options.Create(JwtOptions), null!, null!, null!)
            .GenerateJwt(Manager with { Audience = LexboxAudience.SendAndReceive }, TimeSpan.FromMinutes(1));

        var response = await HgRequest(Basic(AuthKernel.JwtOverBasicAuthUsername, jwt));

        await ShouldBeServed(response);
    }

    [Fact]
    public async Task InvalidJwtOverBasicAuth_IsUnauthorized()
    {
        var response = await HgRequest(Basic(AuthKernel.JwtOverBasicAuthUsername, "aaa.bbb-ccc.ddd_eee"));

        ShouldBeRefused(response, HttpStatusCode.Unauthorized);
    }

    private class FakeHgServer : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(UpstreamBody)
            });
        }
    }

    /// <summary>
    /// Stands in for OpenIddict's validation of an access token. The principal has what OauthController.FinishSignIn
    /// puts in a token: the user's lexbox claims, the granted scopes, and the OAuth authentication type.
    /// </summary>
    private class FakeOAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        private static readonly Dictionary<string, ClaimsPrincipal> Tokens = [];

        public static string IssueToken(LexAuthUser user, string scopes)
        {
            var identity = new ClaimsIdentity(user.GetClaims(),
                AuthKernel.OAuthAuthenticationType,
                LexAuthConstants.NameClaimType,
                LexAuthConstants.RoleClaimType);
            identity.AddClaim(new Claim(LexAuthConstants.ScopeClaimType, scopes));
            //shaped like a JWT, which is what the Basic handler used to choke on
            var token = $"eyJ.{Guid.NewGuid():N}-{Guid.NewGuid():N}.sig_nature";
            lock (Tokens) Tokens[token] = new ClaimsPrincipal(identity);
            return token;
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header) ||
                header.Scheme != "Bearer" || header.Parameter is null)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsPrincipal? principal;
            lock (Tokens) Tokens.TryGetValue(header.Parameter, out principal);
            return Task.FromResult(principal is null
                ? AuthenticateResult.Fail("Unknown token")
                : AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
