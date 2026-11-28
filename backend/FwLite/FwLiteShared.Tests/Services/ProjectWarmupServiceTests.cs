using FwLiteShared.Services;

namespace FwLiteShared.Tests.Services;

public class ProjectWarmupServiceTests
{
    [Theory]
    [InlineData("/project/sena-3/browse", "sena-3")]
    [InlineData("/project/sena-3", "sena-3")]
    [InlineData("/project/sena-3/browse?entryId=1#x", "sena-3")]
    [InlineData("/paratext/project/my-proj/browse", "my-proj")]
    [InlineData("/project/with%20space/browse", "with space")]
    [InlineData("/fwdata/sena-3", null)]
    [InlineData("/", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ProjectCodeFromUrl(string? url, string? expected)
    {
        ProjectWarmupService.ProjectCodeFromUrl(url).Should().Be(expected);
    }
}
