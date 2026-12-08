using System.Runtime.CompilerServices;
using System.Security.Claims;
using FluentAssertions;
using LexBoxApi.Auth;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Testing.LexBoxApi.Auth;

public class DashboardCircuitExpiryHandlerTests
{
    private static readonly DateTimeOffset Expiry = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Expiry.AddMinutes(-5));

    private static async Task<bool> RunActivity(DashboardCircuitExpiryHandler handler)
    {
        var nextCalled = false;
        var activity = handler.CreateInboundActivityHandler(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        // the context has an internal constructor and the handler never reads it
        await activity((CircuitInboundActivityContext)RuntimeHelpers.GetUninitializedObject(typeof(CircuitInboundActivityContext)));
        return nextCalled;
    }

    private async Task<DashboardCircuitExpiryHandler> OpenCircuit(params Claim[] claims)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        var authState = new Mock<AuthenticationStateProvider>();
        authState.Setup(a => a.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(user));
        var handler = new DashboardCircuitExpiryHandler(authState.Object, _time);
        await handler.OnCircuitOpenedAsync(null!, CancellationToken.None);
        return handler;
    }

    [Fact]
    public async Task AllowsActivityBeforeTheTokenExpires()
    {
        var handler = await OpenCircuit(new Claim("exp", Expiry.ToUnixTimeSeconds().ToString()));

        (await RunActivity(handler)).Should().BeTrue();
    }

    [Fact]
    public async Task RefusesActivityOnceTheTokenHasExpired()
    {
        var handler = await OpenCircuit(new Claim("exp", Expiry.ToUnixTimeSeconds().ToString()));
        _time.Advance(TimeSpan.FromMinutes(5));

        await FluentActions.Awaiting(() => RunActivity(handler)).Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task RefusesActivityWhenThePrincipalHasNoExpiry()
    {
        var handler = await OpenCircuit();

        await FluentActions.Awaiting(() => RunActivity(handler)).Should().ThrowAsync<UnauthorizedAccessException>();
    }
}
