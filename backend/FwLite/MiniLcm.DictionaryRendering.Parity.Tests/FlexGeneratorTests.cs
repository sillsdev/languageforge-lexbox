using FlexDictionaryGenerator;
using MiniLcm.Models;
using SIL.LCModel;
using Xunit.Abstractions;

namespace MiniLcm.DictionaryRendering.Parity.Tests;

/// <summary>The oracle itself: FLEx's generator runs on the FLEx bridge's cache for every configuration MiniLcm lists.</summary>
[Trait("Category", "Parity")]
public class FlexGeneratorTests(Sena3ParityFixture fixture, ITestOutputHelper output) : IClassFixture<Sena3ParityFixture>
{
    [Fact]
    public async Task RendersEveryDictionaryConfiguration()
    {
        var configurations = await fixture.Api.GetDictionaryConfigurations()
            .Where(c => c.Type == DictionaryConfigurationType.Dictionary).ToListAsync();
        configurations.Should().NotBeEmpty();

        foreach (var configuration in configurations)
        {
            var path = FlexDictionary.ConfigurationPath(fixture.Api.Cache, configuration.Id);
            path.Should().NotBeNull(configuration.Id);
            var result = FlexDictionary.GenerateDictionary(fixture.Api.Cache, path);
            output.WriteLine($"{configuration.Id}: {result.Entries.Count} entries, {result.Css.Length} characters of CSS");

            result.ConfigurationLabel.Should().Be(configuration.Name);
            result.Entries.Should().NotBeEmpty();
            result.Entries.Should().AllSatisfy(e => e.Html.Should().StartWith("<div class=\""));
            result.Entries.Select(e => e.EntryId).Should().OnlyHaveUniqueItems();
            result.Css.Should().Contain(".entry");
        }
    }

    /// <summary>
    /// Sena 3's reversal indexes have no entries, so this only shows the reversal run works on the bridge's cache.
    /// Checking reversal content needs a project that has reversal entries.
    /// </summary>
    [Fact]
    public async Task RunsOnEveryReversalIndex()
    {
        var configuration = await fixture.Api.GetDictionaryConfiguration("ReversalIndex/AllReversalIndexes");
        configuration.Should().NotBeNull();
        var path = FlexDictionary.ConfigurationPath(fixture.Api.Cache, configuration.Id);
        var indexes = fixture.Api.Cache.ServiceLocator.GetInstance<IReversalIndexRepository>().AllInstances()
            .Select(ri => ri.WritingSystem).ToList();
        indexes.Should().NotBeEmpty();

        foreach (var ws in indexes)
        {
            var result = FlexDictionary.GenerateReversalIndex(fixture.Api.Cache, path, ws);
            output.WriteLine($"{ws}: {result.Entries.Count} reversal entries");
            result.ConfigurationLabel.Should().Be(configuration.Name);
            result.Entries.Should().AllSatisfy(e => e.Html.Should().StartWith("<div class=\""));
        }
    }
}
