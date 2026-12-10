using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using System.Text;
using LexBoxApi.Auth.Attributes;
using LexBoxApi.Auth.Requirements;
using LexBoxApi.Controllers;
using LexBoxApi.Proxies;
using LexCore.Auth;
using LexData;
using LexSyncReverseProxy;
using LexSyncReverseProxy.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Logging;
using Microsoft.OpenApi;
using OpenIddict.Core;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;

namespace LexBoxApi.Auth;

public static class AuthKernel
{
    public const string DefaultScheme = "JwtOrCookie";
    public const string JwtOverBasicAuthUsername = LexAuthConstants.JwtOverBasicAuthUsername;
    public const string AuthCookieName = LexAuthConstants.AuthCookieName;
    public const string OAuthAuthenticationType = "OAuth";

    public static void AddLexBoxAuth(IServiceCollection services,
        IConfigurationRoot configuration,
        IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            IdentityModelEventSource.ShowPII = true;
            IdentityModelEventSource.LogCompleteSecurityArtifact = true;
        }

        services.AddScoped<LexAuthService>();
        services.AddSingleton<IAuthorizationHandler, ValidateUserUpdatedHandler>();
        services.AddSingleton<IAuthorizationHandler, FeatureFlagRequirementHandler>();
        services.AddSingleton<IAuthorizationHandler, ScopeRequirementHandler>();
        services.AddAuthorization(options =>
        {
            //fallback policy is used when there's no auth attribute.
            //default policy is when there's no parameters specified on the auth attribute
            //this will make sure that all endpoints require auth unless they have the AllowAnonymous attribute
            options.FallbackPolicy = options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireDefaultLexboxAuth()
                .Build();

            //don't use RequireDefaultLexboxAuth here because that only allows the default audience
            options.AddPolicy(AllowAnyAudienceAttribute.PolicyName, builder => builder.RequireAuthenticatedUser());
            //we still need this policy, without it the default policy is used which requires the default audience
            options.AddPolicy(RequireScopeAttribute.PolicyName, builder => builder.RequireAuthenticatedUser());
            options.AddPolicy(FeatureFlagRequiredAttribute.PolicyName, builder => builder.RequireDefaultLexboxAuth());
            options.AddPolicy(ProxyKernel.UserHasAccessToProjectPolicy,
                policyBuilder =>
                {
                    policyBuilder.RequireAuthenticatedUser()
                        .AddRequirements(
                            new UserHasAccessToProjectRequirement(),
                            new RequireScopeAttribute(LexboxAuthScope.LexboxApi, LexboxAuthScope.SendAndReceive)
                        );
                });

            // lexicon clients get single files (pictures and audio their entries point to) but not the project's file list
            options.AddPolicy(FileUploadProxy.UserCanDownloadMediaFilesPolicy,
                builder =>
                {
                    builder.RequireAuthenticatedUser()
                        .AddRequirements(
                            new MediaFilesRequirement(false),
                            new RequireScopeAttribute(LexboxAuthScope.LexboxApi, LexboxAuthScope.SendAndReceive,
                                LexboxAuthScope.LexiconRead, LexboxAuthScope.LexiconWrite)
                        );
                });
            options.AddPolicy(FileUploadProxy.UserCanListMediaFilesPolicy,
                builder =>
                {
                    builder.RequireAuthenticatedUser()
                        .AddRequirements(
                            new MediaFilesRequirement(false),
                            new RequireScopeAttribute(LexboxAuthScope.LexboxApi, LexboxAuthScope.SendAndReceive)
                        );
                });
            options.AddPolicy(FileUploadProxy.UserCanUploadMediaFilesPolicy,
                builder =>
                {
                    builder.RequireAuthenticatedUser()
                        .AddRequirements(
                            new MediaFilesRequirement(true),
                            new RequireScopeAttribute(LexboxAuthScope.LexboxApi, LexboxAuthScope.SendAndReceive)
                        );
                });

            options.AddPolicy(LexiconProxy.ListPolicy,
                builder => builder.RequireAuthenticatedUser()
                    .AddRequirements(LexiconReadScope()));
            options.AddPolicy(LexiconProxy.ReadPolicy,
                builder => builder.RequireAuthenticatedUser()
                    .AddRequirements(new LexiconProjectRequirement(false), LexiconReadScope()));
            options.AddPolicy(LexiconProxy.WritePolicy,
                builder => builder.RequireAuthenticatedUser()
                    .AddRequirements(new LexiconProjectRequirement(true),
                        new RequireScopeAttribute(LexboxAuthScope.LexiconWrite, LexboxAuthScope.LexboxApi)));

            options.AddPolicy(AdminRequiredAttribute.PolicyName,
                builder => builder.RequireDefaultLexboxAuth()
                    .RequireAssertion(context => context.User.IsInRole(UserRole.admin.ToString())));
            options.AddPolicy(VerifiedEmailRequiredAttribute.PolicyName,
                builder => builder.RequireDefaultLexboxAuth()
                    .RequireAssertion(context => !context.User.HasClaim(LexAuthConstants.EmailUnverifiedClaimType, "true")));

            //user can create a project if they have the claim or are an admin
            options.AddPolicy(CreateProjectRequiredAttribute.PolicyName,
                builder => builder.RequireDefaultLexboxAuth()
                    .RequireAssertion(context =>
                        context.User.HasClaim(LexAuthConstants.CanCreateProjectClaimType, "true") ||
                        context.User.IsInRole(UserRole.admin.ToString())
                    ));
        });
        services.AddOptions<JwtOptions>()
            .BindConfiguration("Authentication:Jwt")
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<OpenIdOptions>()
            .BindConfiguration("Authentication:OpenId");
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = DefaultScheme;
                options.DefaultChallengeScheme = DefaultScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddPolicyScheme(DefaultScheme,
                "Jwt or cookie",
                options =>
                {
                    options.ForwardDefaultSelector = context =>
                    {
                        if (context.Request.Headers.ContainsKey("Authorization") &&
                            context.Request.Headers.Authorization.ToString().StartsWith("Bearer") &&
                            context.RequestServices.GetService<IOptions<OpenIdOptions>>()?.Value.Enable == true)
                        {
                            //todo this breaks CanUseBearerAuth test
                            //for now this will use oauth
                            return OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
                        }

                        if (context.Request.IsJwtRequest())
                        {
                            return JwtBearerDefaults.AuthenticationScheme;
                        }

                        //jwtOverBasic auth can be performance intensive so we want to avoid it if possible
                        if (context.Request.Cookies.ContainsKey(AuthCookieName))
                        {
                            return CookieAuthenticationDefaults.AuthenticationScheme;
                        }

                        if (context.Request.IsJwtOverBasicAuth(out var jwt))
                        {
                            context.Features.Set(new JwtOverBasicAuthFeature(jwt));
                            return JwtBearerDefaults.AuthenticationScheme;
                        }

                        return CookieAuthenticationDefaults.AuthenticationScheme;
                    };
                })
            .AddCookie(options =>
            {
                configuration.Bind("Authentication:Cookie", options);
                options.LoginPath = "/login";
                options.Cookie.Name = AuthCookieName;
                options.ForwardForbid = JwtBearerDefaults.AuthenticationScheme;
                options.Events = new()
                {
                    OnRedirectToLogin = context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/api/oauth") &&
                            context.Response.StatusCode == StatusCodes.Status200OK)
                        {
                            context.Response.Redirect(context.RedirectUri);
                        }
                        else
                        {
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        }
                        return Task.CompletedTask;
                    }
                };
            })
            .AddJwtBearer(options =>
            {
                var jwtOptions = configuration.GetSection("Authentication:Jwt").Get<JwtOptions>();
                ArgumentNullException.ThrowIfNull(jwtOptions);
                if (jwtOptions.Secret == "==== replace ====")
                {
                    throw new ArgumentException("default jwt secret value used, please specify non default value");
                }

                options.Audience = LexboxAudience.LexboxApi.ToString();
                options.ClaimsIssuer = LexboxAudience.LexboxApi.ToString();
                options.IncludeErrorDetails = true;
                options.TokenValidationParameters = LexAuthService.TokenValidationParameters(jwtOptions);
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var authFeature = context.HttpContext.Features.Get<JwtOverBasicAuthFeature>();
                        if (authFeature is not null)
                        {
                            context.Token = authFeature.Jwt;
                        }
                        else if (context.Request.Query.TryGetValue("jwt", out var jwt))
                        {
                            context.Token = jwt;
                        }

                        return Task.CompletedTask;
                    }
                };
            }).AddGoogle(googleOptions =>
            {
                var googleConfig = configuration.GetSection("Authentication:Google").Get<GoogleOptions>();
                // ArgumentNullException.ThrowIfNull(googleOptions); // Eventually we'll throw if google config not found
                if (googleConfig is not null)
                {
                    googleOptions.ClientId = googleConfig.ClientId;
                    googleOptions.ClientSecret = googleConfig.ClientSecret;
                }

                googleOptions.CallbackPath = "/api/login/signin-google";
                googleOptions.Events.OnTicketReceived = async context =>
                {
                    context.HandleResponse();
                    var loginController = context.HttpContext.RequestServices.GetRequiredService<LoginController>();
                    loginController.ControllerContext.HttpContext = context.HttpContext;
                    //using context.ReturnUri and not context.Properties.RedirectUri because the latter is null
                    var redirectTo = await loginController.CompleteGoogleLogin(context.Principal, context.ReturnUri);
                    context.HttpContext.Response.Redirect(redirectTo);
                };
                // unhandled, a cancelled or stale sign-in (e.g. lost correlation cookie) throws and returns a 500
                googleOptions.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    Activity.Current?.SetTag("app.login_failure", context.Failure?.Message);
                    var query = new Dictionary<string, string?> { ["message"] = "google_login_failed" };
                    // keep the pending destination (e.g. an app's OAuth authorize request) for the retry
                    if (context.Properties?.RedirectUri is { } returnUrl) query["ReturnUrl"] = returnUrl;
                    context.Response.Redirect(QueryHelpers.AddQueryString("/login", query));
                    return Task.CompletedTask;
                };
            });
        services.AddSingleton<JwtTicketDataFormat>();
        //configure cooke auth to use jwt as the ticket format, aka the cookie will be a jwt
        new OptionsBuilder<CookieAuthenticationOptions>(services, CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<JwtTicketDataFormat>((options, format) => options.TicketDataFormat = format);

        var openIdOptions = configuration.GetSection("Authentication:OpenId").Get<OpenIdOptions>();
        if (openIdOptions?.Enable == true) AddOpenId(services, environment);
        services.AddOptions<AuthenticationOptions>().ValidateOnStart();
    }

    public static void AddOpenId(IServiceCollection services, IHostEnvironment environment)
    {
        services.Add(ScopeRequestFixer.Descriptor.ServiceDescriptor);
        //openid server
        services.AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore().UseDbContext<LexBoxDbContext>();
                options.UseQuartz();
            })
            .AddServer(options =>
            {
                options.RegisterScopes("openid", "profile", "email");
                options.RegisterScopes([..Enum.GetNames<LexboxAuthScope>().Select(s => s.ToLower())]);
                //todo add application claims
                options.RegisterClaims("aud", "email", "exp", "iss", "iat", "sub", "name");
                options.SetAuthorizationEndpointUris("api/oauth/open-id-auth");
                options.SetTokenEndpointUris("api/oauth/token");
                options.SetIntrospectionEndpointUris("api/oauth/introspect");
                options.SetUserInfoEndpointUris("api/oauth/userinfo");
                options.Configure(serverOptions =>
                {
                    serverOptions.TokenValidationParameters.AuthenticationType = OAuthAuthenticationType;
                    serverOptions.Handlers.Add(ScopeRequestFixer.Descriptor);
                });

                options.SetAccessTokenLifetime(TimeSpan.FromHours(1));
                //note, if we want to change this, then we also need to change the certificate lifetime so we don't have tokens that last longer than the certificate
                //basically this means that the renewBefore should be increased to the token lifetime + 1, just be careful we don't get to close to the
                //certificate legnth. If the cert is only good for 90 days and we renew too soon then it won't actually be valid for very long.
                options.SetRefreshTokenLifetime(TimeSpan.FromDays(14));
                options.AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow();

                options.RequireProofKeyForCodeExchange();//best practice to use PKCE with auth code flow and no implicit flow

                if (environment.IsDevelopment())
                {
                    options.AddDevelopmentEncryptionCertificate();
                    options.AddDevelopmentSigningCertificate();
                }
                // Non-development PEMs: OauthPemOpenIddictServerConfigurer registers current + optional
                // last-seen/previous slots. See docs:
                // https://documentation.openiddict.com/configuration/encryption-and-signing-credentials.html

                var aspnetCoreBuilder = options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough();
                if (environment.IsDevelopment())
                {
                    aspnetCoreBuilder.DisableTransportSecurityRequirement();
                }
            })
            .AddValidation(options =>
            {
                options.Configure(validationOptions =>
                    validationOptions.TokenValidationParameters.AuthenticationType = OAuthAuthenticationType);
                options.UseLocalServer();
                options.UseAspNetCore();
                options.AddAudiences(Enum.GetValues<LexboxAudience>().Where(a => a != LexboxAudience.Unknown).Select(a => a.ToString()).ToArray());
                options.EnableAuthorizationEntryValidation();
            });

        if (!environment.IsDevelopment())
        {
            services.AddSingleton<IConfigureOptions<OpenIddictServerOptions>, OauthPemOpenIddictServerConfigurer>();

            // Content-hash poll invalidates server + validation options together so UseLocalServer()
            // re-imports keys after PEM mount updates (k8s Secret ..data swaps).
            services.AddSingleton<OauthPemOptionsChangeTokenSource>();
            services.AddSingleton<IOptionsChangeTokenSource<OpenIddictServerOptions>>(
                sp => sp.GetRequiredService<OauthPemOptionsChangeTokenSource>());
            services.AddSingleton<IOptionsChangeTokenSource<OpenIddictValidationOptions>>(
                sp => sp.GetRequiredService<OauthPemOptionsChangeTokenSource>());
            services.AddHostedService(sp => sp.GetRequiredService<OauthPemOptionsChangeTokenSource>());
        }

        //ensure that validation happens on startup, not on the first request which requires authentication
        services.AddOptions<OpenIddictCoreOptions>().ValidateOnStart();
        services.AddOptions<OpenIddictServerOptions>().ValidateOnStart();
        services.AddOptions<OpenIddictValidationOptions>().ValidateOnStart();
        services.AddOptions<OpenIddictServerAspNetCoreOptions>().ValidateOnStart();
    }

    //the general LexboxApi scope (browser sessions, The Combine) also reads, FW Lite's SendAndReceive does not
    private static RequireScopeAttribute LexiconReadScope() =>
        new(LexboxAuthScope.LexiconRead, LexboxAuthScope.LexiconWrite, LexboxAuthScope.LexboxApi);

    public static AuthorizationPolicyBuilder RequireDefaultLexboxAuth(this AuthorizationPolicyBuilder builder)
    {
        return builder.RequireAuthenticatedUser()
            .AddRequirements(new RequireScopeAttribute(LexboxAuthScope.LexboxApi, true){IsDefault = true});
    }

    public static bool IsJwtRequest(this HttpRequest request)
    {
        return (request.Headers.ContainsKey("Authorization") &&
                request.Headers.Authorization.ToString().StartsWith("Bearer")) ||
               request.Query.ContainsKey("jwt");
    }

    public static bool IsJwtOverBasicAuth(this HttpRequest request, [MaybeNullWhen(false)] out string jwt)
    {
        jwt = null;
        if (!request.Headers.TryGetValue("Authorization", out var authHeader)) return false;
        if (!AuthenticationHeaderValue.TryParse(authHeader.ToString(), out var header))
            return false;
        if (!header.Scheme.Equals("basic", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(header.Parameter)) return false;
        var basicAuth = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter));
        var (username, password) = basicAuth.Split(':') switch
        {
            ["", ""] => (null, null),
            [var u, var p] => (u, p),
            _ => (null, null)
        };
        if (username is null || password is null) return false;
        if (!username.Equals(JwtOverBasicAuthUsername, StringComparison.OrdinalIgnoreCase)) return false;
        jwt = password;
        return true;
    }

    public record JwtOverBasicAuthFeature(string Jwt);
}
