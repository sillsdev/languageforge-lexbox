using System.Security.Claims;
using LexBoxApi.Controllers;
using LexCore.Auth;
using OpenIddict.Abstractions;

namespace Testing.LexBoxApi.Auth;

public class OauthIdentityTests
{
    //claims of the lexbox cookie which say something about the cookie, not about the user
    private static readonly string[] CookieOnlyClaims = ["scope", "exp", "iat", "nbf", "iss", "jti"];

    private static readonly LexAuthUser DbUser = new()
    {
        Id = Guid.NewGuid(),
        Email = "test@test.com",
        Name = "test",
        Role = UserRole.user,
        Locale = "en",
        UpdatedDate = 200,
    };

    private static ClaimsPrincipal BrowserSession()
    {
        //what LoginController.Login signs in, plus what the jwt cookie adds
        var principal = (DbUser with { Scopes = [LexboxAuthScope.LexboxApi], UpdatedDate = 100 }).GetPrincipal("Password");
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaims([
            new Claim("exp", "1900000000"),
            new Claim("iat", "1800000000"),
            new Claim("nbf", "1800000000"),
            new Claim("iss", nameof(LexboxAudience.LexboxApi)),
            new Claim("jti", "abc123"),
        ]);
        return principal;
    }

    /// <summary>
    /// the principal OpenIddict hands back at the token endpoint, the granted scopes are in its private claims
    /// </summary>
    private static ClaimsPrincipal StoredInToken(params string[] grantedScopes)
    {
        var identity = OauthController.CreateIdentity(DbUser with { UpdatedDate = 100 },
            BrowserSession(),
            new OpenIddictRequest { Scope = string.Join(' ', grantedScopes) },
            isTokenRequest: false);
        identity.SetAuthorizationId("authorization-1");
        return new ClaimsPrincipal(identity);
    }

    [Theory]
    [InlineData("openid profile")]
    [InlineData("openid profile sendandreceive offline_access")]
    public void AuthorizationRequest_GrantsExactlyTheRequestedScopes(string requestedScopes)
    {
        var identity = OauthController.CreateIdentity(DbUser,
            BrowserSession(),
            new OpenIddictRequest { Scope = requestedScopes },
            isTokenRequest: false);

        identity.GetScopes().Should().BeEquivalentTo(requestedScopes.Split(' '));
        identity.Claims.Select(c => c.Type).Should().NotContain(CookieOnlyClaims);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AuthorizationRequestWithoutScope_GrantsNoScopes(string? requestedScopes)
    {
        var identity = OauthController.CreateIdentity(DbUser,
            BrowserSession(),
            new OpenIddictRequest { Scope = requestedScopes },
            isTokenRequest: false);

        identity.GetScopes().Should().BeEmpty();
        identity.Claims.Select(c => c.Type).Should().NotContain(CookieOnlyClaims);
    }

    [Fact]
    public void AuthorizationRequest_DoesNotTrustOAuthClaimsInTheSession()
    {
        var session = BrowserSession();
        ((ClaimsIdentity)session.Identity!).SetScopes("lexboxapi").SetAuthorizationId("someone-elses");

        var identity = OauthController.CreateIdentity(DbUser,
            session,
            new OpenIddictRequest { Scope = null },
            isTokenRequest: false);

        identity.GetScopes().Should().BeEmpty();
        identity.GetAuthorizationId().Should().BeNull();
    }

    [Fact]
    public void TokenRequest_KeepsTheGrantedScopes()
    {
        //refresh token exchange: no scope in the request, FW Lite depends on this
        var stored = StoredInToken("openid", "profile", "sendandreceive", "offline_access");

        var identity = OauthController.CreateIdentity(DbUser,
            stored,
            new OpenIddictRequest { GrantType = OpenIddictConstants.GrantTypes.RefreshToken, Scope = null },
            isTokenRequest: true);

        identity.GetScopes().Should().BeEquivalentTo("openid", "profile", "sendandreceive", "offline_access");
        identity.GetAuthorizationId().Should().Be("authorization-1");
        identity.Claims.Select(c => c.Type).Should().NotContain(CookieOnlyClaims);
    }

    [Fact]
    public void TokenRequest_TakesUserClaimsFromTheDatabaseUser()
    {
        var identity = OauthController.CreateIdentity(DbUser,
            StoredInToken("openid", "sendandreceive"),
            new OpenIddictRequest { GrantType = OpenIddictConstants.GrantTypes.RefreshToken },
            isTokenRequest: true);

        identity.FindAll(LexAuthConstants.UpdatedDateClaimType).Select(c => c.Value).Should().Equal("200");
        identity.FindAll(LexAuthConstants.IdClaimType).Select(c => c.Value).Should().Equal(DbUser.Id.ToString());
        identity.FindAll(OpenIddictConstants.Claims.PreferredUsername).Select(c => c.Value).Should().Equal("test");
        identity.GetAudiences().Should().Equal(nameof(LexboxAudience.LexboxApi));
    }

    [Fact]
    public void IssuedIdentity_IsAnOAuthIdentity()
    {
        var identity = OauthController.CreateIdentity(DbUser,
            BrowserSession(),
            new OpenIddictRequest { Scope = "openid" },
            isTokenRequest: false);
        identity.AuthenticationType.Should().Be(LexAuthConstants.OAuthAuthenticationType);
    }
}
