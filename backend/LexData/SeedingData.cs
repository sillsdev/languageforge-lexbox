using System.Collections.Immutable;
using LexCore;
using LexCore.Auth;
using LexCore.Entities;
using LexData.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace LexData;

public class SeedingData(
    LexBoxDbContext lexBoxDbContext,
    IOptions<DbConfig> dbConfig,
    IHostEnvironment environment,
    IOpenIddictApplicationManager applicationManager)
{
    public static bool OAuthSeeded { get; private set; } = false;

    public static readonly Guid TestAdminId = new("cf430ec9-e721-450a-b6a1-9a853212590b");
    public static readonly Guid QaAdminId = new("99b00c58-0dc7-4fe4-b6f2-c27b828811e0");
    private static readonly Guid MangerId = new("703701a8-005c-4747-91f2-ac7650455118");
    public static readonly Guid EditorId = new("6dc9965b-4021-4606-92df-133fcce75fcb");
    public static readonly Guid TestOrgId = new("292c80e6-a815-4cd1-9ea2-34bd01274de6");
    private static readonly Guid SecondTestOrgId = new("a748bd8b-6348-4980-8dee-6de8b63e4a39");
    public static readonly Guid Sena3ProjId = new("0ebc5976-058d-4447-aaa7-297f8569f968");
    public static readonly Guid ElawaProjId = new("9e972940-8a8e-4b29-a609-bdc2f93b3507");
    public static readonly Guid EmptyProjId = new("762b50e8-2e09-4ed4-a48d-775e1ada78e8");

    public async Task SeedIfNoUsers(CancellationToken cancellationToken = default)
    {
        await SeedOAuth(cancellationToken);
        if (await lexBoxDbContext.Users.CountAsync(cancellationToken) > 0)
        {
            return;
        }

        await SeedUserData(cancellationToken);
    }

    public async Task SeedDatabase(CancellationToken cancellationToken = default)
    {
        await SeedOAuth(cancellationToken);
        await SeedUserData(cancellationToken);
    }

    private const string PwSalt = "password-salt";

    private async Task SeedUserData(CancellationToken cancellationToken = default)
    {
        if (environment.IsProduction()) return;
        //NOTE: When seeding make sure you provide a constant Id like I have done here,
        // this will allow us to call seed multiple times without creating new entities each time.
        if (string.IsNullOrEmpty(dbConfig.Value.DefaultSeedUserPassword))
            throw new Exception("DefaultSeedUserPassword is not set");
        var passwordHash = PasswordHashing.HashPassword(dbConfig.Value.DefaultSeedUserPassword, PwSalt, false);
        lexBoxDbContext.Attach(new User
        {
            Id = TestAdminId,
            Email = "admin@test.com",
            Name = "Test Admin",
            Username = "admin",
            Salt = PwSalt,
            PasswordHash = passwordHash,
            IsAdmin = true,
            EmailVerified = true,
            CanCreateProjects = true,
        });
        if (!string.IsNullOrEmpty(dbConfig.Value.QaAdminEmail))
        {
            lexBoxDbContext.Attach(new User
            {
                Id = QaAdminId,
                Email = dbConfig.Value.QaAdminEmail,
                Name = "Qa Admin",
                Username = null,
                Salt = PwSalt,
                PasswordHash = passwordHash,
                IsAdmin = true,
                EmailVerified = true,
                CanCreateProjects = true
            });
        }

        lexBoxDbContext.Attach(new User
        {
            Id = new Guid("79198d79-3f69-4de5-914f-96c336e58f94"),
            Email = "user@test.com",
            Name = "Test User",
            Username = "user",
            Salt = PwSalt,
            PasswordHash = passwordHash,
            IsAdmin = false,
            EmailVerified = false,
            CanCreateProjects = false,
        });

        lexBoxDbContext.Attach(new Project
        {
            Id = Sena3ProjId,
            Name = "Sena 3",
            Code = "sena-3",
            Type = ProjectType.FLEx,
            ProjectOrigin = ProjectMigrationStatus.Migrated,
            LastCommit = DateTimeOffset.UtcNow,
            RetentionPolicy = RetentionPolicy.Dev,
            FlexProjectMetadata = new FlexProjectMetadata
            {
                LexEntryCount = -1
            },
            IsConfidential = null,
            Organizations = [],
            Users =
            [
                new()
                {
                    Id = new Guid("4605acee-da24-4e50-ba34-73aa5708a6fc"),
                    Role = ProjectRole.Manager,
                    User = new()
                    {
                        Id = MangerId,
                        Email = "manager@test.com",
                        Name = "Test Manager",
                        Username = "manager",
                        IsAdmin = false,
                        Salt = PwSalt,
                        PasswordHash = passwordHash,
                        EmailVerified = true,
                        CanCreateProjects = true,
                    }
                },
                new()
                {
                    Id = new Guid("0b505d9d-e15f-4e5f-beef-40e2b8bebb41"),
                    Role = ProjectRole.Editor,
                    User = new()
                    {
                        Id = EditorId,
                        Email = "editor@test.com",
                        Name = "Test Editor",
                        Username = "editor",
                        IsAdmin = false,
                        Salt = PwSalt,
                        PasswordHash = passwordHash,
                        EmailVerified = true,
                        CanCreateProjects = false
                    }
                },
            ]
        });
        lexBoxDbContext.Attach(new Project
        {
            Id = ElawaProjId,
            Name = "Elawa",
            Description = "Eastern Lawa project",
            Code = "elawa-dev-flex",
            Type = ProjectType.FLEx,
            FlexProjectMetadata = new(),
            ProjectOrigin = ProjectMigrationStatus.Migrated,
            LastCommit = DateTimeOffset.UtcNow,
            RetentionPolicy = RetentionPolicy.Dev,
            IsConfidential = false,
            Organizations = [],
            Users = [],
        });
        lexBoxDbContext.Attach(new Project
        {
            Id = EmptyProjId,
            Name = "Empty",
            Description = "Empty project",
            Code = "empty-dev-flex",
            Type = ProjectType.FLEx,
            ProjectOrigin = ProjectMigrationStatus.Migrated,
            LastCommit = DateTimeOffset.UtcNow,
            RetentionPolicy = RetentionPolicy.Dev,
            IsConfidential = true,
            Organizations = [],
            Users = [],
        });

        lexBoxDbContext.Attach(new Organization
        {
            Id = TestOrgId,
            Name = "Test Org",
            Projects = [],
            Members =
            [
                new OrgMember
                {
                    Id = new Guid("d8e4fb61-6a39-421b-b852-4bdba658d345"), Role = OrgRole.Admin, UserId = MangerId,
                },
                new OrgMember
                {
                    Id = new Guid("1f8bbfd2-1502-456c-94ee-c982650ba325"), Role = OrgRole.User, UserId = EditorId,
                }
            ]
        });

        lexBoxDbContext.Attach(new Organization
        {
            Id = SecondTestOrgId,
            Name = "Second Test Org",
            Projects = [],
            Members =
            [
                new OrgMember
                {
                    Id = new Guid("03d54e43-ba53-410f-adc2-5ae0bc3cfb21"), Role = OrgRole.Admin, UserId = MangerId,
                },
                new OrgMember
                {
                    Id = new Guid("d00c7149-c3b2-448a-93ed-9ba2746d38f0"), Role = OrgRole.User, UserId = EditorId,
                },
                new OrgMember
                {
                    Id = new Guid("3035a412-8503-465b-8525-b60aaadd9488"), Role = OrgRole.User, UserId = TestAdminId,
                },
            ]
        });

        lexBoxDbContext.Attach(new OrgProjects
        {
            Id = new Guid("f659eb4c-0289-475d-b44a-095ffddb31c8"),
            OrgId = TestOrgId,
            ProjectId = Sena3ProjId,
        });

        lexBoxDbContext.Attach(new OrgProjects
        {
            Id = new Guid("9b642e86-9f72-46db-baa6-0984beb5b815"),
            OrgId = TestOrgId,
            ProjectId = ElawaProjId,
        });

        lexBoxDbContext.Attach(new OrgProjects
        {
            Id = new Guid("65ea538d-9692-4456-a82e-04ab89fb6aff"),
            OrgId = TestOrgId,
            ProjectId = EmptyProjId,
        });

        foreach (var entry in lexBoxDbContext.ChangeTracker.Entries())
        {
            var exists = await entry.GetDatabaseValuesAsync(cancellationToken) is not null;
            entry.State = exists ? EntityState.Modified : EntityState.Added;
        }

        await lexBoxDbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SeedOAuth(CancellationToken token = default)
    {
        var dbApps = await applicationManager.ListAsync(cancellationToken: token)
            .ToDictionaryAsync(async (object app, CancellationToken ct) => await applicationManager.GetClientIdAsync(app, ct) ?? throw new InvalidOperationException("ClientId is null"), cancellationToken: token);
        var seedApps = OAuthApps;
        foreach (var clientId in dbApps.Keys.Union(seedApps.Keys))
        {
            var dbApp = dbApps.GetValueOrDefault(clientId);
            var seedApp = seedApps.GetValueOrDefault(clientId);
            await ((dbApp, seedApp) switch
            {
                { dbApp: null, seedApp: not null } => CreateApp(seedApp, token),
                { dbApp: not null, seedApp: null } => applicationManager.DeleteAsync(dbApp, token),
                { dbApp: not null, seedApp: not null } => UpdateApp(dbApp, seedApp, token),
                _ => ValueTask.CompletedTask
            });
        }

        async ValueTask CreateApp(OpenIddictApplicationDescriptor seedApp, CancellationToken token)
        {
            await applicationManager.CreateAsync(seedApp, token);
        }

        async ValueTask UpdateApp(object dbApp, OpenIddictApplicationDescriptor seedApp, CancellationToken token)
        {
            await applicationManager.PopulateAsync(dbApp, seedApp, token);
            await applicationManager.UpdateAsync(dbApp, token);
        }

        OAuthSeeded = true;
    }
    private Dictionary<string, OpenIddictApplicationDescriptor> OAuthApps => Enumerable.ToDictionary(
    [
        ..environment.IsProduction() ? [] : DevApps,
        new OpenIddictApplicationDescriptor
        {
            ClientId = "becf2856-0690-434b-b192-a4032b72067f", //must be guid for MSAL
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ApplicationType = OpenIddictConstants.ApplicationTypes.Native, //native allows the redirect port to be dynamic
            DisplayName = "FieldWorks Lite",
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Prefixes.Scope + LexboxAuthScope.SendAndReceive.ToString().ToLower()
            },
            // port is dynamic due to the nature of the native app
            RedirectUris = {
                new Uri("http://localhost/api/auth/oauth-callback"),
                new Uri("http://127.0.0.1/api/auth/oauth-callback"),
                new Uri("http://localhost"),//handles system web view case
                new Uri("msalbecf2856-0690-434b-b192-a4032b72067f://auth")//handles android web view callback
            }
        },
        new OpenIddictApplicationDescriptor
        {
            ClientId = "the-combine",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ApplicationType = OpenIddictConstants.ApplicationTypes.Native, //native allows the redirect port to be dynamic
            DisplayName = "The Combine",
            //explicit requires the user to consent, Implicit does not, External requires an admin to approve, not currently supported
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Prefixes.Scope + LexboxAuthScope.LexboxApi.ToString().ToLower()
            },
            RedirectUris = {
                new Uri("http://localhost:5000/v1/auth/oauth-callback"), // dev with npm start
                new Uri("https://thecombine.localhost/v1/auth/oauth-callback"), // dev with Docker
                new Uri("https://thecombine.localhost:5000/v1/auth/oauth-callback"), // dev with Rancher
                new Uri("https://qa-kube.thecombine.app/v1/auth/oauth-callback"), // QA environment
                new Uri("https://thecombine.app/v1/auth/oauth-callback") // Production environment
            }
        },
        new OpenIddictApplicationDescriptor
        {
            ClientId = "webonary",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ApplicationType = OpenIddictConstants.ApplicationTypes.Web, //web requires the redirect uri to match exactly
            DisplayName = "Webonary",
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                //covers Send/Receive and listing the user's projects (api/crdt/listProjects)
                OpenIddictConstants.Permissions.Prefixes.Scope + LexboxAuthScope.SendAndReceive.ToString().ToLower()
            },
            RedirectUris = {
                new Uri("http://localhost:5173/api/auth/callback"), // dev
                new Uri("https://new.webonary.org/api/auth/callback"),
            }
        },
        LexiconApp("lexicon-site-generator","Lexicon site generator (prototype)"),
        LexiconApp("lexicon-viewer", "Lexicon viewer (prototype)"),
        LexiconApp("lexicon-mcp-server", "Lexicon MCP server (prototype)"),
        LexiconApp("lexicon-lift-tool", "Lexicon LIFT tool (prototype)", canWrite: true),
        LexiconApp("dictionary-app-builder", "Dictionary App Builder", canWrite: true),
    ], a => a.ClientId ?? throw new InvalidOperationException("ClientId is null"));

    /// <summary>
    /// A lexicon API client: a native app with a loopback redirect on any port, like FieldWorks Lite.
    /// </summary>
    private static OpenIddictApplicationDescriptor LexiconApp(string clientId, string displayName, bool canWrite = false)
    {
        var app = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ApplicationType = OpenIddictConstants.ApplicationTypes.Native, //native allows the redirect port to be dynamic
            DisplayName = displayName,
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Prefixes.Scope + LexboxAuthScope.LexiconRead.ToString().ToLower()
            },
            RedirectUris =
            {
                new Uri("http://localhost/oauth-callback"),
                new Uri("http://127.0.0.1/oauth-callback"),
            }
        };
        if (canWrite)
            app.Permissions.Add(OpenIddictConstants.Permissions.Prefixes.Scope + LexboxAuthScope.LexiconWrite.ToString().ToLower());
        return app;
    }

    private IEnumerable<OpenIddictApplicationDescriptor> DevApps => [
        new OpenIddictApplicationDescriptor
        {
            ClientId = "oidc-debugger",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ApplicationType = OpenIddictConstants.ApplicationTypes.Web,
            DisplayName = "Oidc Debugger",
            //explicit requires the user to consent, Implicit does not, External requires an admin to approve, not currently supported
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Profile
            },
            RedirectUris = { new Uri("https://oidcdebugger.com/debug") }
        },
    ];

    public async Task CleanUpSeedData()
    {
        await lexBoxDbContext.Users.Where(u => u.Salt == PwSalt).ExecuteDeleteAsync();
        await lexBoxDbContext.Projects.Where(p => p.Code == "sena-3").ExecuteDeleteAsync();
    }
}
