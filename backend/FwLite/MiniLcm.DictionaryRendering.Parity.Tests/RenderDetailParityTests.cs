using System.Xml.Linq;
using FlexDictionaryGenerator;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Core.Text;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;
using SIL.LCModel.Utils;

namespace MiniLcm.DictionaryRendering.Parity.Tests;

/// <summary>What Sena 3 doesn't have, so <see cref="RenderParityTests"/> can't tell. These do fail on any difference.</summary>
[Trait("Category", "Parity")]
public class RenderDetailParityTests(Sena3ParityFixture fixture) : IClassFixture<Sena3ParityFixture>
{
    [Fact]
    public async Task LinksSubsensePicturesAndAllomorphFieldsRenderAsInFlex()
    {
        var cache = fixture.Api.Cache;
        var services = cache.ServiceLocator;
        ILexEntry entry = null!;
        NonUndoableUnitOfWorkHelper.Do(cache.ActionHandlerAccessor, () =>
        {
            var field = services.GetInstance<IFwMetaDataCacheManaged>()
                .AddCustomField("MoForm", "Remark", CellarPropertyType.String, 0, "", WritingSystemServices.kwsAnal, Guid.Empty);
            entry = services.GetInstance<ILexEntryFactory>().Create();
            entry.LexemeFormOA = services.GetInstance<IMoStemAllomorphFactory>().Create();
            entry.LexemeFormOA.Form.set_String(cache.DefaultVernWs, "zzz");
            var allomorph = services.GetInstance<IMoStemAllomorphFactory>().Create();
            entry.AlternateFormsOS.Add(allomorph);
            allomorph.Form.set_String(cache.DefaultVernWs, "zzy");
            cache.DomainDataByFlid.SetString(allomorph.Hvo, field, TsStringUtils.MakeString("a remark", cache.DefaultAnalWs));

            var sense = services.GetInstance<ILexSenseFactory>().Create();
            entry.SensesOS.Add(sense);
            var link = TsStringUtils.MakeString("a link", cache.DefaultAnalWs).GetBldr();
            link.SetStrPropValue(0, link.Length, (int)FwTextPropType.ktptObjData, (char)FwObjDataTypes.kodtExternalPathName + "https://example.org/");
            link.SetStrPropValue(0, link.Length, (int)FwTextPropType.ktptNamedStyle, "Hyperlink");
            sense.Definition.set_String(cache.DefaultAnalWs, link.GetString());
            var subsense = services.GetInstance<ILexSenseFactory>().Create();
            sense.SensesOS.Add(subsense);
            subsense.Definition.set_String(cache.DefaultAnalWs, "a subsense");
            var file = Path.Combine(cache.LangProject.LinkedFilesRootDir, "Pictures", "subsense.png");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, [1, 2, 3]);
            var picture = services.GetInstance<ICmPictureFactory>().Create();
            subsense.PicturesOS.Add(picture);
            picture.UpdatePicture(file, null, CmFolderTags.LocalPictures, 0);
        });
        const string id = "Dictionary/Details";
        SaveConfiguration(id);

        var flex = FlexDictionary.GenerateDictionary(cache, FlexDictionary.ConfigurationPath(cache, id));
        var setup = await RenderSetup.Read(fixture.Api, id, RenderParityTests.Inputs(flex.Inputs));
        // MiniLcm has the path of a picture in the linked files, and not where that folder is
        var expected = flex.Entries.Single(e => e.EntryId == entry.Guid).Html.Replace(cache.LangProject.LinkedFilesRootDir + Path.DirectorySeparatorChar, "");
        var report = RenderParity.Measure(setup, [(entry.Guid, expected)]);

        expected.Should().Contain("a remark").And.Contain("href=\"https://example.org/\"").And.Contain("subsense.png");
        report.Mismatches.Where(mismatch => mismatch.Entry == entry.Guid).Should().BeEmpty();
    }

    /// <summary>FLEx's own root configuration, with the allomorphs and their custom field shown.</summary>
    private void SaveConfiguration(string id)
    {
        var configuration = XDocument.Load(FlexDictionary.ConfigurationPath(fixture.Api.Cache, "Dictionary/Root"));
        configuration.Root!.SetAttributeValue("name", "Details");
        foreach (var allomorphs in configuration.Descendants("ConfigurationItem").Where(item => (string?)item.Attribute("field") == "AlternateFormsOS"))
        {
            allomorphs.SetAttributeValue("isEnabled", "true");
            allomorphs.Add(new XElement("ConfigurationItem", new XAttribute("name", "Remark"), new XAttribute("isEnabled", "true"),
                new XAttribute("isCustomField", "true"), new XAttribute("before", " "), new XAttribute("field", "Remark")));
        }
        var path = Path.Combine(LcmFileHelper.GetConfigSettingsDir(fixture.Api.Cache.ProjectId.ProjectFolder), id + ".fwdictconfig");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        configuration.Save(path);
    }
}
