using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json;
using LexBoxApi.Auth;
using LexCore.Auth;
using LexData;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace LexBoxApi.Controllers;

[ApiController]
[Route("/api/oauth")]
public class OauthController(
    LexAuthService lexAuthService,
    IOpenIddictApplicationManager? applicationManager =  null,
    IOpenIddictAuthorizationManager? authorizationManager = null
) : ControllerBase
{
    private IOpenIddictApplicationManager? applicationManager = applicationManager;
    private IOpenIddictAuthorizationManager? authorizationManager = authorizationManager;

    [MemberNotNull(nameof(applicationManager), nameof(authorizationManager))]
    private void AssertOAuthSetup() {
        if (applicationManager is null) throw new InvalidOperationException("applicationManager is null");
        if (authorizationManager is null) throw new InvalidOperationException("authorizationManager is null");
    }

    [HttpGet("open-id-auth")]
    [HttpPost("open-id-auth")]
    [ProducesResponseType(400)]
    [ProducesDefaultResponseType]
    public async Task<ActionResult> Authorize()
    {
        AssertOAuthSetup();
        var request = HttpContext.GetOpenIddictServerRequest();
        if (request is null)
        {
            return BadRequest();
        }

        if (IsAcceptRequest())
        {
            return await FinishSignIn(User, request, isTokenRequest: false);
        }

        // Retrieve the user principal stored in the authentication cookie.
        // If the user principal can't be extracted or the cookie is too old, redirect the user to the login page.
        var result = await HttpContext.AuthenticateAsync();
        if (!result.Succeeded ||
            result.Principal.Identity?.IsAuthenticated is not true ||
            request.HasPromptValue(OpenIddictConstants.PromptValues.Login) ||
            IsExpired(request, result))
        {
            // If the client application requested promptless authentication,
            // return an error indicating that the user is not logged in.
            if (request.HasPromptValue(OpenIddictConstants.PromptValues.None))
            {
                return Forbid(
                    authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                    properties: new AuthenticationProperties(new Dictionary<string, string?>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] =
                            OpenIddictConstants.Errors.LoginRequired,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                            "The user is not logged in."
                    }));
            }

            // To avoid endless login -> authorization redirects, the prompt=login flag
            // is removed from the authorization request payload before redirecting the user.
            var prompt = string.Join(" ", request.GetPromptValues().Remove(OpenIddictConstants.PromptValues.Login));

            var parameters = Request.HasFormContentType
                ? Request.Form.Where(parameter => parameter.Key != OpenIddictConstants.Parameters.Prompt).ToList()
                : Request.Query.Where(parameter => parameter.Key != OpenIddictConstants.Parameters.Prompt).ToList();

            parameters.Add(KeyValuePair.Create(OpenIddictConstants.Parameters.Prompt, new StringValues(prompt)));

            return Challenge(
                authenticationSchemes: CookieAuthenticationDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties
                {
                    RedirectUri = Request.PathBase + Request.Path + QueryString.Create(parameters)
                });
        }

        var user = result.Principal;
        ArgumentNullException.ThrowIfNull(user);

        var requestClientId = request.ClientId;
        ArgumentException.ThrowIfNullOrEmpty(requestClientId);
        var application = await applicationManager.FindByClientIdAsync(requestClientId) ??
                          throw new InvalidOperationException(
                              "Details concerning the calling client application cannot be found.");
        var applicationId = await applicationManager.GetIdAsync(application) ??
                            throw new InvalidOperationException("The calling client application could not be found.");

        // Retrieve the permanent authorizations associated with the user and the calling client application.
        var authorizations = await authorizationManager.FindAsync(
            subject: GetUserId(user).ToString(),
            client: applicationId,
            status: OpenIddictConstants.Statuses.Valid,
            type: OpenIddictConstants.AuthorizationTypes.Permanent,
            scopes: request.GetScopes()).ToListAsync();

        switch (await applicationManager.GetConsentTypeAsync(application))
        {
            // If the consent is implicit or if an authorization was found,
            // return an authorization response without displaying the consent form.
            case OpenIddictConstants.ConsentTypes.Implicit:
            case OpenIddictConstants.ConsentTypes.External when authorizations.Count is not 0:
            case OpenIddictConstants.ConsentTypes.Explicit when authorizations.Count is not 0 && !request.HasPromptValue(OpenIddictConstants.PromptValues.Consent):

                return await FinishSignIn(user, request, applicationId, authorizations, isTokenRequest: false);

            // If the consent is external (e.g when authorizations are granted by a sysadmin),
            // immediately return an error if no authorization can be found in the database.
            case OpenIddictConstants.ConsentTypes.External when authorizations.Count is 0:
                return Forbid(
                    authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                    properties: new AuthenticationProperties(new Dictionary<string, string?>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.ConsentRequired,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                            "The logged in user is not allowed to access this client application."
                    }));

            // At this point, no authorization was found in the database and an error must be returned
            // if the client application specified prompt=none in the authorization request.
            case OpenIddictConstants.ConsentTypes.Explicit when request.HasPromptValue(OpenIddictConstants.PromptValues.None):
            case OpenIddictConstants.ConsentTypes.Systematic when request.HasPromptValue(OpenIddictConstants.PromptValues.None):
                return Forbid(
                    authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                    properties: new AuthenticationProperties(new Dictionary<string, string?>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.ConsentRequired,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                            "Interactive user consent is required."
                    }));

            // In every other case, send user to consent page
            default:
                var parameters = Request.HasFormContentType
                    ? Request.Form.ToList()
                    : Request.Query.ToList();
                var data = JsonSerializer.Serialize(parameters.ToDictionary(pair => pair.Key, pair => pair.Value.ToString()));
                var queryString = new QueryString()
                    .Add("appName", await applicationManager.GetDisplayNameAsync(application) ?? "Unknown app")
                    .Add("scope", request.Scope ?? "")
                    .Add("postback", data);
                return Redirect($"/authorize{queryString.Value}");
        }
    }

    private static bool IsExpired(OpenIddictRequest request, AuthenticateResult result)
    {
        // If a max_age parameter was provided, ensure that the cookie is not too old.
        return (request.MaxAge != null && result.Properties?.IssuedUtc != null &&
                DateTimeOffset.UtcNow - result.Properties.IssuedUtc >
                TimeSpan.FromSeconds(request.MaxAge.Value));
    }

    private bool IsAcceptRequest()
    {
        return Request.Method == "POST" && Request.Form.ContainsKey("submit.accept") && User.Identity?.IsAuthenticated == true;
    }

    [HttpPost("token")]
    [AllowAnonymous]
    public async Task<ActionResult> Exchange()
    {
        AssertOAuthSetup();
        var request = HttpContext.GetOpenIddictServerRequest() ??
                      throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        // Retrieve the claims principal stored in the authorization code/refresh token.
        var result = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (!result.Succeeded || result.Principal.Identity?.IsAuthenticated is not true)
        {
            return Forbid(
                authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.InvalidGrant,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                        "The token is no longer valid."
                }));
        }

        return await FinishSignIn(result.Principal, request, isTokenRequest: true);
    }

    private async Task<ActionResult> FinishSignIn(ClaimsPrincipal user, OpenIddictRequest request, bool isTokenRequest)
    {
        AssertOAuthSetup();
        var requestClientId = request.ClientId;
        ArgumentException.ThrowIfNullOrEmpty(requestClientId);
        var application = await applicationManager.FindByClientIdAsync(requestClientId) ??
                          throw new InvalidOperationException(
                              "Details concerning the calling client application cannot be found.");
        // Retrieve the permanent authorizations associated with the user and the calling client application.
        var applicationId = await applicationManager.GetIdAsync(application) ?? throw new InvalidOperationException("The calling client application could not be found.");
        var authorizations = await authorizationManager.FindAsync(
            subject: GetUserId(user).ToString(),
            client: applicationId,
            status: OpenIddictConstants.Statuses.Valid,
            type: OpenIddictConstants.AuthorizationTypes.Permanent,
            scopes: request.GetScopes()).ToListAsync();

        //allow cors response for redirect hosts
        var redirectUrisAsync = await applicationManager.GetRedirectUrisAsync(application);
        Response.Headers.AccessControlAllowOrigin = redirectUrisAsync
            .Select(uri => new Uri(uri))
            .Where(uri => request.RedirectUri is not null && uri.Host == new Uri(request.RedirectUri).Host)
            .Select(uri => uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.Unescaped)).ToArray();

        // Note: this check is here to ensure a malicious user can't abuse this POST-only endpoint and
        // force it to return a valid response without the external authorization.
        if (authorizations.Count is 0 &&
            await applicationManager.HasConsentTypeAsync(application, OpenIddictConstants.ConsentTypes.External))
        {
            return Forbid(
                authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.ConsentRequired,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                        "The logged in user is not allowed to access this client application."
                }));
        }

        if (!await lexAuthService.CanUserLogin(GetUserId(user)))
        {
            return Forbid(
                authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.InvalidGrant,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                        "User account is locked."
                }));
        }

        return await FinishSignIn(user, request, applicationId, authorizations, isTokenRequest);
    }
    private async Task<ActionResult> FinishSignIn(ClaimsPrincipal user, OpenIddictRequest request, string applicationId, List<object> authorizations, bool isTokenRequest)
    {
        AssertOAuthSetup();
        var userId = GetUserId(user);
        var (lexAuthUser, _) = await lexAuthService.GetUserById(userId);
        if (lexAuthUser is null)
        {
            return Forbid(authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.AccessDenied,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                        "User account is not found."
                }));
        }

        var identity = CreateIdentity(lexAuthUser, user, request, isTokenRequest);
        // identity.SetResources(await _scopeManager.ListResourcesAsync(identity.GetScopes()).ToListAsync());

        // Automatically create a permanent authorization to avoid requiring explicit consent
        // for future authorization or token requests containing the same scopes.
        var authorization = authorizations.LastOrDefault();
        authorization ??= await authorizationManager.CreateAsync(
            identity: identity,
            subject : userId.ToString(),
            client  : applicationId,
            type    : OpenIddictConstants.AuthorizationTypes.Permanent,
            scopes  : identity.GetScopes());

        identity.SetAuthorizationId(await authorizationManager.GetIdAsync(authorization));
        identity.SetDestinations(GetDestinations);

        // Returning a SignInResult will ask OpenIddict to issue the appropriate access/identity tokens.
        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Creates the claims-based identity that will be used by OpenIddict to generate tokens.
    /// </summary>
    /// <param name="lexAuthUser">the user as it is in the database right now</param>
    /// <param name="user">who is signing in: the cookie session at the authorization endpoint,
    /// or the principal stored in the authorization code/refresh token at the token endpoint</param>
    /// <param name="request">the authorization or token request</param>
    /// <param name="isTokenRequest">true at the token endpoint, false at the authorization endpoint</param>
    internal static ClaimsIdentity CreateIdentity(LexAuthUser lexAuthUser, ClaimsPrincipal user, OpenIddictRequest request, bool isTokenRequest)
    {
        List<Claim> lexAuthClaims = [
            .. lexAuthUser.GetClaims(),
            // MSAL derives IAccount.Username from preferred_username. Without it, most platforms fall back to the
            // name claim, but MSAL on iOS falls back to the literal "Missing from the token response", and FwLite
            // then persists that as the commit author. Emit the same value other platforms end up with.
            new Claim(OpenIddictConstants.Claims.PreferredUsername, lexAuthUser.Name),
        ];
        IEnumerable<Claim> allClaims = [
            .. lexAuthClaims,
            // OpenIddict keeps what it needs to know about the grant (scopes, authorization, ...) in private claims
            // of the principal stored in the authorization code/refresh token, those must survive the exchange.
            // Nothing else is carried over: the session cookie's own scope, exp, iss etc. say nothing about this grant.
            .. isTokenRequest
                ? user.Claims.Where(claim => claim.Type.StartsWith(OpenIddictConstants.Claims.Prefixes.Private) &&
                                             !lexAuthClaims.Any(c => c.Type == claim.Type))
                : []
        ];

        var identity = new ClaimsIdentity(
            authenticationType: AuthKernel.OAuthAuthenticationType,
            claims: allClaims,
            nameType: OpenIddictConstants.Claims.Name,
            roleType: OpenIddictConstants.Claims.Role);

        // Note: in this sample, the granted scopes match the requested scope
        // but you may want to allow the user to uncheck specific scopes.
        // For that, simply restrict the list of scopes before calling SetScopes.
        // request scope may be null when exchanging tokens, so we want to keep the existing scopes
        if (!string.IsNullOrEmpty(request.Scope))
            identity.SetScopes(request.GetScopes());
        identity.SetAudiences(LexboxAudience.LexboxApi.ToString());
        return identity;
    }

    private static Guid GetUserId(ClaimsPrincipal? principal)
    {
        var id = principal?.FindFirst(LexAuthConstants.IdClaimType)?.Value;
        if (id is null or [])
        {
            throw new InvalidOperationException("The user identifier cannot be found.");
        }
        return Guid.Parse(id);
    }

    private static IEnumerable<string> GetDestinations(Claim claim)
    {
        // Note: by default, claims are NOT automatically included in the access and identity tokens.
        // To allow OpenIddict to serialize them, you must attach them a destination, that specifies
        // whether they should be included in access tokens, in identity tokens or in both.

        var claimsIdentity = claim.Subject;
        ArgumentNullException.ThrowIfNull(claimsIdentity);
        switch (claim.Type)
        {
            case OpenIddictConstants.Claims.Name:
            case OpenIddictConstants.Claims.PreferredUsername:
                yield return OpenIddictConstants.Destinations.AccessToken;

                if (claimsIdentity.HasScope(OpenIddictConstants.Scopes.Profile))
                    yield return OpenIddictConstants.Destinations.IdentityToken;

                yield break;
            case OpenIddictConstants.Claims.Username:
                yield return OpenIddictConstants.Destinations.AccessToken;

                if (claimsIdentity.HasScope(OpenIddictConstants.Scopes.Profile))
                    yield return OpenIddictConstants.Destinations.IdentityToken;

                yield break;

            case OpenIddictConstants.Claims.Email:
                yield return OpenIddictConstants.Destinations.AccessToken;

                if (claimsIdentity.HasScope(OpenIddictConstants.Scopes.Email))
                    yield return OpenIddictConstants.Destinations.IdentityToken;

                yield break;

            case OpenIddictConstants.Claims.Role:
                yield return OpenIddictConstants.Destinations.AccessToken;

                if (claimsIdentity.HasScope(OpenIddictConstants.Scopes.Roles))
                    yield return OpenIddictConstants.Destinations.IdentityToken;

                yield break;

            // Never include the security stamp in the access and identity tokens, as it's a secret value.
            case "AspNet.Identity.SecurityStamp": yield break;

            default:
                yield return OpenIddictConstants.Destinations.AccessToken;
                yield break;
        }
    }
}
