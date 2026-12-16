using System.Text.Json;
using System.Xml.Linq;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.DictionaryConfigurations;
using FwDataMiniLcmBridge.Tests.Fixtures;
using MiniLcm.Models;

namespace FwDataMiniLcmBridge.Tests;

[Collection(ProjectLoaderFixture.Name)]
public class DictionaryConfigurationTests(ProjectLoaderFixture fixture) : IDisposable
{
    private static readonly string[] ShippedIds =
        ["Dictionary/Hybrid", "Dictionary/Lexeme", "Dictionary/Root", "ReversalIndex/AllReversalIndexes"];

    private readonly FwDataMiniLcmApi _api = fixture.NewProjectApi("DictionaryConfigurationTests", "en", "en");

    public void Dispose() => _api.Dispose();

    private string ProjectDirectory(string folder) =>
        Path.Combine(_api.Cache.ProjectId.ProjectFolder, "ConfigurationSettings", folder);

    private static XDocument ShippedXml(string id)
    {
        var assembly = typeof(FwDataMiniLcmApi).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(r => r.Replace('\\', '/') == $"ShippedDefaults/{id}.fwdictconfig");
        using var stream = assembly.GetManifestResourceStream(resource)!;
        return XDocument.Load(stream);
    }

    private void SaveProjectFile(string folder, string name, XDocument xml)
    {
        Directory.CreateDirectory(ProjectDirectory(folder));
        xml.Save(Path.Combine(ProjectDirectory(folder), name + DictionaryConfigurationStore.FileExtension));
    }

    [Fact]
    public async Task NewProject_ListsFlexShippedDefaults()
    {
        var configurations = await _api.GetDictionaryConfigurations().ToArrayAsync();

        configurations.Select(c => c.Id).Should().Equal(ShippedIds);
        configurations.Should().AllSatisfy(c =>
        {
            c.IsShippedDefault.Should().BeTrue();
            c.Name.Should().NotBeNullOrEmpty();
            c.Parts.Should().NotBeEmpty();
        });
        configurations.Single(c => c.Id == "Dictionary/Root").IsRootBased.Should().BeTrue();
        configurations.Single(c => c.Id == "ReversalIndex/AllReversalIndexes").Type.Should().Be(DictionaryConfigurationType.ReversalIndex);
    }

    [Fact]
    public async Task ShippedDefault_ReadsTheWholeTree()
    {
        var root = await _api.GetDictionaryConfiguration("Dictionary/Root");

        root.Should().NotBeNull();
        root.Version.Should().BeGreaterThan(0);
        root.HomographConfiguration.Should().BeNull("FLEx writes it from project settings when it saves a project copy");
        var mainEntry = root.Parts[0];
        mainEntry.Field.Should().Be("LexEntry");
        var senses = mainEntry.Children.Should().Contain(n => n.Options is DictionarySenseOptions).Which;
        senses.Children.Should().NotBeEmpty();
        Flatten(root).Should().Contain(n => n.Options is DictionaryWritingSystemOptions);
        Flatten(root).Should().Contain(n => n.ReferenceItem != null, "Root shares the subentries node via SharedItems");
        root.SharedItems.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ProjectFile_OverridesTheShippedDefaultOfTheSameName()
    {
        var xml = ShippedXml("Dictionary/Root");
        xml.Root!.SetAttributeValue("name", "Our dictionary");
        SaveProjectFile("Dictionary", "Root", xml);

        var root = await _api.GetDictionaryConfiguration("Dictionary/Root");
        root.Should().NotBeNull();
        root.Name.Should().Be("Our dictionary");
        root.IsShippedDefault.Should().BeFalse();

        var all = await _api.GetDictionaryConfigurations().ToArrayAsync();
        all.Select(c => c.Id).Should().BeEquivalentTo(ShippedIds);
        all.Single(c => c.Id == "Dictionary/Root").Name.Should().Be("Our dictionary");
    }

    [Fact]
    public async Task ProjectOnlyFile_IsListedAlongsideTheDefaults()
    {
        var xml = ShippedXml("ReversalIndex/AllReversalIndexes");
        xml.Root!.SetAttributeValue("name", "English");
        xml.Root!.SetAttributeValue("writingSystem", "en");
        SaveProjectFile("ReversalIndex", "en", xml);

        var all = await _api.GetDictionaryConfigurations().ToArrayAsync();
        all.Select(c => c.Id).Should().BeEquivalentTo([.. ShippedIds, "ReversalIndex/en"]);
        var english = await _api.GetDictionaryConfiguration("ReversalIndex/en");
        english.Should().NotBeNull();
        english.WritingSystem.Should().Be("en");
        english.Type.Should().Be(DictionaryConfigurationType.ReversalIndex);
    }

    [Theory]
    [InlineData("Root")]
    [InlineData("Dictionary/")]
    [InlineData("Dictionary/..")]
    [InlineData("Dictionary/../Dictionary/Root")]
    [InlineData("Dictionary\\Root")]
    [InlineData("Other/Root")]
    [InlineData("Dictionary/Missing")]
    public async Task UnknownOrInvalidId_ReturnsNull(string id)
    {
        (await _api.GetDictionaryConfiguration(id)).Should().BeNull();
    }

    [Fact]
    public async Task UnknownAttribute_FailsRatherThanDroppingData()
    {
        var xml = ShippedXml("Dictionary/Lexeme");
        xml.Root!.Element("ConfigurationItem")!.SetAttributeValue("somethingNew", "true");
        SaveProjectFile("Dictionary", "Lexeme", xml);

        var act = () => _api.GetDictionaryConfiguration("Dictionary/Lexeme");
        (await act.Should().ThrowAsync<InvalidDataException>())
            .WithMessage("*'Dictionary/Lexeme'*somethingNew*");
    }

    [Theory]
    [InlineData("Dictionary/Root")]
    [InlineData("Dictionary/Lexeme")]
    [InlineData("Dictionary/Hybrid")]
    [InlineData("ReversalIndex/AllReversalIndexes")]
    public async Task Json_RoundTrips(string id)
    {
        var configuration = await _api.GetDictionaryConfiguration(id);
        var json = JsonSerializer.Serialize(configuration);

        var copy = JsonSerializer.Deserialize<DictionaryConfiguration>(json);

        copy.Should().BeEquivalentTo(configuration, o => o.PreferringRuntimeMemberTypes());
        JsonSerializer.Serialize(copy).Should().Be(json);
        json.Should().Contain("\"kind\":\"sense\"");
    }

    private static IEnumerable<DictionaryConfigurationNode> Flatten(DictionaryConfiguration configuration) =>
        configuration.Parts.Concat(configuration.SharedItems).SelectMany(Flatten);

    private static IEnumerable<DictionaryConfigurationNode> Flatten(DictionaryConfigurationNode node) =>
        node.Children.SelectMany(Flatten).Prepend(node);
}
