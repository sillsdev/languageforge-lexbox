using LexBoxApi.Controllers;
using Microsoft.AspNetCore.Mvc;

namespace Testing.LexBoxApi;

public class LoginControllerRedirectTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/project/my-project?tab=a")]
    [InlineData("/user?emailResult=verifiedEmail")]
    [InlineData("/api/oauth/open-id-auth?client_id=x&redirect_uri=http%3A%2F%2Flocalhost%2Fcallback&prompt=")]
    public void KeepsLocalUrls(string url)
    {
        LoginController.LocalUrlOrHome(url).Should().Be(url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.test")]
    [InlineData("https://evil.test//other.test")]
    [InlineData("//evil.test")]
    [InlineData("/\\evil.test")]
    [InlineData("\\\\evil.test")]
    [InlineData("/\t/evil.test")]
    [InlineData(" //evil.test")]
    [InlineData("evil.test")]
    [InlineData("javascript:alert(1)")]
    public void SendsOtherUrlsHome(string? url)
    {
        LoginController.LocalUrlOrHome(url).Should().Be("/home");
    }

    [Theory]
    [InlineData("https://evil.test", "/home")]
    [InlineData("/project/my-project", "/project/my-project")]
    public void GoogleLoginOnlyRedirectsToLocalUrls(string redirectTo, string expected)
    {
        var controller = new LoginController(null!, null!, null!, null!, null!, null!, null!);

        var result = controller.GoogleLogin(redirectTo);

        result.Should().BeOfType<ChallengeResult>().Which.Properties!.RedirectUri.Should().Be(expected);
    }
}
