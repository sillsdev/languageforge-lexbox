using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace LexBoxApi.Auth;

/// <summary>
/// A Blazor circuit authorizes once, when it connects, so without this an open dashboard tab keeps working after
/// the JWT it was opened with has expired. Every inbound circuit event is refused (ending the circuit) once that
/// token's expiry has passed, which is what every HTTP request already enforces.
/// </summary>
public sealed class DashboardCircuitExpiryHandler(AuthenticationStateProvider authenticationStateProvider, TimeProvider timeProvider) : CircuitHandler
{
    private DateTimeOffset? _expires;
    private bool _opened;

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        _expires = GetExpiry((await authenticationStateProvider.GetAuthenticationStateAsync()).User);
        _opened = true;
    }

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
    {
        return context =>
        {
            EnsureNotExpired();
            return next(context);
        };
    }

    internal void EnsureNotExpired()
    {
        // No recorded expiry means we could not tell, so fail closed
        if (_opened && _expires is { } expires && timeProvider.GetUtcNow() < expires) return;
        throw new UnauthorizedAccessException("The session this dashboard was opened with has expired, reload the page");
    }

    internal static DateTimeOffset? GetExpiry(ClaimsPrincipal user)
    {
        return long.TryParse(user.FindFirst(JwtRegisteredClaimNames.Exp)?.Value, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
    }
}
