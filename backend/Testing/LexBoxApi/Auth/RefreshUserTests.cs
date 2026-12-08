using System.Security.Claims;
using LexBoxApi.Auth;
using LexCore.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Testing.LexBoxApi.Auth;

public class RefreshUserTests
{
    private readonly Mock<IAuthenticationService> _authenticationService = new();
    private readonly DefaultHttpContext _httpContext;
    private readonly LexAuthService _lexAuthService;

    public RefreshUserTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_authenticationService.Object);
        _httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var httpContextAccessor = new HttpContextAccessor { HttpContext = _httpContext };
        _lexAuthService = new LexAuthService(
            new OptionsWrapper<JwtOptions>(JwtOptions.TestingOptions),
            //a token that is not a session must be handled without the database
            null!,
            httpContextAccessor,
            new LoggedInContext(httpContextAccessor, NullLogger<LoggedInContext>.Instance));
    }

    private void VerifyNoCookieIssued()
    {
        _authenticationService.Verify(a => a.SignInAsync(It.IsAny<HttpContext>(),
                It.IsAny<string?>(),
                It.IsAny<ClaimsPrincipal>(),
                It.IsAny<AuthenticationProperties?>()),
            Times.Never);
        _httpContext.Response.Headers.SetCookie.Should().BeEmpty();
    }

    [Theory]
    [InlineData(LexboxAuthScope.SendAndReceive)]
    [InlineData(LexboxAuthScope.SendAndReceiveRefresh)]
    [InlineData(LexboxAuthScope.ForgotPassword)]
    [InlineData(LexboxAuthScope.RegisterAccount)]
    public async Task NarrowToken_IsNotifiedButGetsNoCookie(LexboxAuthScope scope)
    {
        _httpContext.User = TestPrincipals.Lexbox(UserRole.admin, scope);

        var user = await _lexAuthService.RefreshUser(LexAuthConstants.ProjectsClaimType);

        VerifyNoCookieIssued();
        _httpContext.Response.Headers[LexAuthConstants.JwtUpdatedHeader].ToString()
            .Should().Be(LexAuthConstants.ProjectsClaimType);
        user.Should().NotBeNull();
        user!.Scopes.Should().Equal(scope);
    }

    [Theory]
    [InlineData(LexboxAuthScope.SendAndReceive)]
    [InlineData(LexboxAuthScope.LexboxApi)]
    public async Task OAuthToken_IsNotifiedButGetsNoCookie(LexboxAuthScope scope)
    {
        _httpContext.User = TestPrincipals.OAuth(UserRole.user, scope);

        var user = await _lexAuthService.RefreshUser();

        VerifyNoCookieIssued();
        _httpContext.Response.Headers[LexAuthConstants.JwtUpdatedHeader].ToString().Should().Be("all");
        user.Should().NotBeNull();
    }
}
