using LexBoxApi.Auth;
using LexBoxApi.Auth.Attributes;
using LexBoxApi.Controllers;
using LexCore.Auth;

namespace Testing.LexBoxApi.Auth;

public class ScopeEnforcementTests : IDisposable
{
    private readonly EndpointAuthorization _auth = new();

    public void Dispose()
    {
        _auth.Dispose();
    }

    // --- audience fallback ---

    [Fact]
    public async Task LexboxTokenWithoutScope_FallsBackToItsAudience()
    {
        //browser cookies built from new LexAuthUser(dbUser) have no scope and rely on this
        var cookie = TestPrincipals.Lexbox();
        (await _auth.IsAllowedByFallbackPolicy(cookie)).Should().BeTrue();
        LexAuthUser.FromClaimsPrincipal(cookie)!.HasScope(LexboxAuthScope.LexboxApi).Should().BeTrue();
    }

    [Fact]
    public async Task OAuthTokenWithoutScope_IsRefusedByTheFallbackPolicy()
    {
        (await _auth.IsAllowedByFallbackPolicy(TestPrincipals.OAuth())).Should().BeFalse();
    }

    [Fact]
    public async Task OAuthTokenWithOnlyIdentityScopes_IsRefusedByTheFallbackPolicy()
    {
        var token = TestPrincipals.OAuth(UserRole.user, LexboxAuthScope.openid, LexboxAuthScope.profile);
        (await _auth.IsAllowedByFallbackPolicy(token)).Should().BeFalse();
    }

    [Theory]
    [InlineData(nameof(CrdtController.ListProjects))]
    [InlineData(nameof(CrdtController.ListProjectsWithDownloadRights))]
    [InlineData(nameof(CrdtController.CheckConnection))]
    public async Task OAuthTokenWithoutScope_IsRefusedBySendAndReceiveEndpoints(string action)
    {
        (await _auth.IsAllowed<CrdtController>(TestPrincipals.OAuth(), action)).Should().BeFalse();
    }

    [Fact]
    public async Task OAuthTokenWithoutScope_IsRefusedByScopedEndpointsAndPolicies()
    {
        var token = TestPrincipals.OAuth(UserRole.admin);
        (await _auth.IsAllowed<LoginController>(token, nameof(LoginController.RefreshJwt))).Should().BeFalse();
        (await _auth.IsAllowed<SyncController>(token, nameof(SyncController.TriggerSync))).Should().BeFalse();
        (await _auth.IsAllowed(token, AdminRequiredAttribute.PolicyName)).Should().BeFalse();
        (await _auth.IsAllowed(token, AuthKernel.LfClassicPolicy)).Should().BeFalse();
        //the change hub
        (await _auth.IsAllowed(token,
            new RequireScopeAttribute(LexboxAuthScope.LexboxApi, LexboxAuthScope.SendAndReceive))).Should().BeFalse();
    }

    [Fact]
    public void OAuthTokenWithoutScope_HasNoScopes()
    {
        var user = LexAuthUser.FromClaimsPrincipal(TestPrincipals.OAuth());
        user.Should().NotBeNull();
        foreach (var scope in Enum.GetValues<LexboxAuthScope>())
        {
            user!.HasScope(scope).Should().BeFalse($"a token without scopes should not have {scope}");
        }
    }

    [Fact]
    public async Task OAuthTokenWithSendAndReceiveScope_CanStillSyncButNotUseTheGeneralApi()
    {
        //FW Lite
        var token = TestPrincipals.OAuth(UserRole.user,
            LexboxAuthScope.openid, LexboxAuthScope.profile, LexboxAuthScope.SendAndReceive);
        (await _auth.IsAllowed<CrdtController>(token, nameof(CrdtController.ListProjectsWithDownloadRights))).Should().BeTrue();
        (await _auth.IsAllowed<SyncController>(token, nameof(SyncController.TriggerSync))).Should().BeTrue();
        (await _auth.IsAllowed<LoginController>(token, nameof(LoginController.RefreshJwt))).Should().BeTrue();
        (await _auth.IsAllowed(token,
            new RequireScopeAttribute(LexboxAuthScope.LexboxApi, LexboxAuthScope.SendAndReceive))).Should().BeTrue();
        (await _auth.IsAllowedByFallbackPolicy(token)).Should().BeFalse();
        LexAuthUser.FromClaimsPrincipal(token)!.HasScope(LexboxAuthScope.SendAndReceive).Should().BeTrue();
        LexAuthUser.FromClaimsPrincipal(token)!.HasScope(LexboxAuthScope.LexboxApi).Should().BeFalse();
    }

    [Fact]
    public async Task OAuthTokenWithLexboxApiScope_CanUseTheGeneralApi()
    {
        var token = TestPrincipals.OAuth(UserRole.user, LexboxAuthScope.LexboxApi);
        (await _auth.IsAllowedByFallbackPolicy(token)).Should().BeTrue();
    }

    // --- /api/lfclassic ---

    [Fact]
    public async Task LfClassic_AllowsBrowserSessions()
    {
        (await _auth.IsAllowed(TestPrincipals.Lexbox(), AuthKernel.LfClassicPolicy)).Should().BeTrue();
        (await _auth.IsAllowed(TestPrincipals.Lexbox(UserRole.user, LexboxAuthScope.LexboxApi),
            AuthKernel.LfClassicPolicy)).Should().BeTrue();
    }

    [Theory]
    [InlineData(LexboxAuthScope.ForgotPassword)]
    [InlineData(LexboxAuthScope.RegisterAccount)]
    [InlineData(LexboxAuthScope.SendAndReceive)]
    [InlineData(LexboxAuthScope.SendAndReceiveRefresh)]
    [InlineData(LexboxAuthScope.LexiconRead)]
    [InlineData(LexboxAuthScope.LexiconWrite)]
    [InlineData(LexboxAuthScope.openid)]
    public async Task LfClassic_RefusesNarrowTokens(LexboxAuthScope scope)
    {
        (await _auth.IsAllowed(TestPrincipals.Lexbox(UserRole.admin, scope), AuthKernel.LfClassicPolicy))
            .Should().BeFalse();
        (await _auth.IsAllowed(TestPrincipals.OAuth(UserRole.admin, scope), AuthKernel.LfClassicPolicy))
            .Should().BeFalse();
    }

    // --- getProjectToken ---

    [Fact]
    public async Task GetProjectToken_AllowsTheFlexRefreshToken()
    {
        var flexToken = TestPrincipals.Lexbox(UserRole.user, LexboxAuthScope.SendAndReceiveRefresh);
        (await _auth.IsAllowed<IntegrationController>(flexToken, nameof(IntegrationController.GetProjectToken)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task GetProjectToken_RefusesEveryOtherScope()
    {
        (await _auth.IsAllowed<IntegrationController>(TestPrincipals.Lexbox(UserRole.admin),
            nameof(IntegrationController.GetProjectToken))).Should().BeFalse("a session without a scope claim is not a refresh token");
        foreach (var scope in Enum.GetValues<LexboxAuthScope>().Except([LexboxAuthScope.SendAndReceiveRefresh]))
        {
            (await _auth.IsAllowed<IntegrationController>(TestPrincipals.Lexbox(UserRole.admin, scope),
                nameof(IntegrationController.GetProjectToken))).Should().BeFalse($"{scope} is not a refresh token");
        }
    }

    // --- sync admin actions ---

    public static TheoryData<string> SyncAdminActions => new()
    {
        nameof(SyncController.RegenerateProjectSnapshot),
        nameof(SyncController.BlockProject),
        nameof(SyncController.UnblockProject),
        nameof(SyncController.RequestCrdtSnapshotRebuild),
    };

    [Theory]
    [MemberData(nameof(SyncAdminActions))]
    public async Task SyncAdminActions_AllowAdminSessions(string action)
    {
        (await _auth.IsAllowed<SyncController>(TestPrincipals.Lexbox(UserRole.admin), action)).Should().BeTrue();
        (await _auth.IsAllowed<SyncController>(TestPrincipals.Lexbox(UserRole.admin, LexboxAuthScope.LexboxApi), action))
            .Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(SyncAdminActions))]
    public async Task SyncAdminActions_RefuseAdminsWithASendAndReceiveToken(string action)
    {
        (await _auth.IsAllowed<SyncController>(TestPrincipals.Lexbox(UserRole.admin, LexboxAuthScope.SendAndReceive), action))
            .Should().BeFalse();
        (await _auth.IsAllowed<SyncController>(TestPrincipals.OAuth(UserRole.admin, LexboxAuthScope.SendAndReceive), action))
            .Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(SyncAdminActions))]
    public async Task SyncAdminActions_RefuseNonAdmins(string action)
    {
        (await _auth.IsAllowed<SyncController>(TestPrincipals.Lexbox(UserRole.user, LexboxAuthScope.LexboxApi), action))
            .Should().BeFalse();
    }
}
