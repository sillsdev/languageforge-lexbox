using System.Reflection;
using System.Security.Claims;
using LexBoxApi.Auth;
using LexCore.Auth;
using LexSyncReverseProxy.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace Testing.LexBoxApi.Auth;

/// <summary>
/// Evaluates the real authorization policies from <see cref="AuthKernel"/> against a principal, the way the
/// authorization middleware does for an endpoint, without a server or database.
/// </summary>
public sealed class EndpointAuthorization : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly IAuthorizationPolicyProvider _policyProvider;
    private readonly IAuthorizationService _authorizationService;

    public EndpointAuthorization()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        AuthKernel.AddLexBoxAuth(services,
            new ConfigurationManager(),
            new HostingEnvironment { EnvironmentName = Environments.Production });
        //project membership needs a request and a database, these tests are only about scopes
        services.AddSingleton<IAuthorizationHandler, ProjectAccessGranted>();
        _services = services.BuildServiceProvider();
        _policyProvider = _services.GetRequiredService<IAuthorizationPolicyProvider>();
        _authorizationService = _services.GetRequiredService<IAuthorizationService>();
    }

    public async Task<bool> IsAllowed(ClaimsPrincipal user, string policyName)
    {
        var policy = await _policyProvider.GetPolicyAsync(policyName);
        policy.Should().NotBeNull($"policy {policyName} should be registered");
        return (await _authorizationService.AuthorizeAsync(user, policy!)).Succeeded;
    }

    public async Task<bool> IsAllowed(ClaimsPrincipal user, params IAuthorizationRequirement[] requirements)
    {
        return (await _authorizationService.AuthorizeAsync(user, null, requirements)).Succeeded;
    }

    /// <summary>
    /// an endpoint without any auth attributes
    /// </summary>
    public async Task<bool> IsAllowedByFallbackPolicy(ClaimsPrincipal user)
    {
        var policy = await _policyProvider.GetFallbackPolicyAsync();
        policy.Should().NotBeNull();
        return (await _authorizationService.AuthorizeAsync(user, policy!)).Succeeded;
    }

    /// <summary>
    /// Builds the policy of a controller action from its attributes like AuthorizationMiddleware does
    /// </summary>
    public async Task<bool> IsAllowed<TController>(ClaimsPrincipal user, string actionName)
    {
        var action = typeof(TController).GetMethod(actionName,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        action.Should().NotBeNull($"{typeof(TController).Name}.{actionName} should exist");
        object[] metadata =
        [
            ..typeof(TController).GetCustomAttributes(inherit: true),
            ..action!.GetCustomAttributes(inherit: true)
        ];
        metadata.OfType<IAllowAnonymous>().Should().BeEmpty();

        var policy = await AuthorizationPolicy.CombineAsync(_policyProvider, metadata.OfType<IAuthorizeData>());
        var requirementData = metadata.OfType<IAuthorizationRequirementData>().ToArray();
        if (requirementData.Length > 0)
        {
            var requirementPolicy = new AuthorizationPolicyBuilder();
            foreach (var data in requirementData)
            {
                requirementPolicy.AddRequirements(data.GetRequirements().ToArray());
            }

            policy = policy is null
                ? requirementPolicy.Build()
                : AuthorizationPolicy.Combine(policy, requirementPolicy.Build());
        }

        policy ??= await _policyProvider.GetFallbackPolicyAsync();
        policy.Should().NotBeNull();
        return (await _authorizationService.AuthorizeAsync(user, policy!)).Succeeded;
    }

    public void Dispose()
    {
        _services.Dispose();
    }

    private class ProjectAccessGranted : AuthorizationHandler<UserHasAccessToProjectRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context,
            UserHasAccessToProjectRequirement requirement)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }
}

public static class TestPrincipals
{
    private static LexAuthUser User(UserRole role) => new()
    {
        Id = Guid.NewGuid(),
        Email = "test@test.com",
        Name = "test",
        Role = role,
        Locale = "en",
        UpdatedDate = 100,
        Projects = [new AuthUserProject(global::LexCore.Entities.ProjectRole.Manager, Guid.NewGuid())],
    };

    /// <summary>
    /// a cookie or jwt minted by lexbox itself, without scopes it looks like a cookie from new LexAuthUser(dbUser)
    /// </summary>
    public static ClaimsPrincipal Lexbox(UserRole role = UserRole.user, params LexboxAuthScope[] scopes)
    {
        var user = User(role);
        if (scopes.Length > 0) user.Scopes = scopes;
        return user.GetPrincipal("Testing");
    }

    /// <summary>
    /// an access token issued by our OAuth server, as seen by the api: always has the LexboxApi audience
    /// </summary>
    public static ClaimsPrincipal OAuth(UserRole role = UserRole.user, params LexboxAuthScope[] scopes)
    {
        var claims = User(role).GetClaims().ToList();
        claims.Should().Contain(c => c.Type == LexAuthConstants.AudienceClaimType && c.Value == nameof(LexboxAudience.LexboxApi));
        claims.Should().NotContain(c => c.Type == LexAuthConstants.ScopeClaimType);
        if (scopes.Length > 0)
        {
            claims.Add(new Claim(LexAuthConstants.ScopeClaimType,
                string.Join(' ', scopes.Select(s => s.ToString().ToLower()))));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims,
            LexAuthConstants.OAuthAuthenticationType,
            LexAuthConstants.EmailClaimType,
            LexAuthConstants.RoleClaimType));
    }
}
