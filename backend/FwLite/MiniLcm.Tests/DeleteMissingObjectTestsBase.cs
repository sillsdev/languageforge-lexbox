namespace MiniLcm.Tests;

/// <summary>
/// Deletes and removes are tolerant: when the target (or its owner) is already deleted, they do nothing rather than throw.
/// Sync relies on this, e.g. deleting a sense whose entry an earlier step already deleted.
/// </summary>
public abstract class DeleteMissingObjectTestsBase : MiniLcmTestBase
{
    private readonly Guid _entryId = Guid.NewGuid();
    private readonly Guid _senseId = Guid.NewGuid();
    private readonly Guid _exampleSentenceId = Guid.NewGuid();

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await Api.CreateEntry(new Entry
        {
            Id = _entryId,
            LexemeForm = { { "en", "apple" } },
            Senses =
            [
                new Sense
                {
                    Id = _senseId,
                    Gloss = { { "en", "fruit" } },
                    ExampleSentences = [new ExampleSentence { Id = _exampleSentenceId, Sentence = { { "en", new RichString("an apple") } } }]
                }
            ]
        });
    }

    [Fact]
    public async Task DeleteEntry_AlreadyDeleted()
    {
        await Api.DeleteEntry(_entryId);
        await Api.DeleteEntry(_entryId);
        (await Api.GetEntry(_entryId)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteSense_AlreadyDeleted()
    {
        await Api.DeleteSense(_entryId, _senseId);
        await Api.DeleteSense(_entryId, _senseId);
        (await Api.GetSense(_entryId, _senseId)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteSense_EntryDeleted()
    {
        await Api.DeleteEntry(_entryId);
        await Api.DeleteSense(_entryId, _senseId);
    }

    [Fact]
    public async Task DeleteExampleSentence_AlreadyDeleted()
    {
        await Api.DeleteExampleSentence(_entryId, _senseId, _exampleSentenceId);
        await Api.DeleteExampleSentence(_entryId, _senseId, _exampleSentenceId);
        (await Api.GetExampleSentence(_entryId, _senseId, _exampleSentenceId)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteExampleSentence_SenseDeleted()
    {
        await Api.DeleteSense(_entryId, _senseId);
        await Api.DeleteExampleSentence(_entryId, _senseId, _exampleSentenceId);
    }

    [Fact]
    public async Task DeletePicture_NotOnSense() => await Api.DeletePicture(_entryId, _senseId, Guid.NewGuid());

    [Fact]
    public async Task RemoveTranslation_NotOnExampleSentence() =>
        await Api.RemoveTranslation(_entryId, _senseId, _exampleSentenceId, Guid.NewGuid());

    [Fact]
    public async Task RemoveTranslation_ExampleSentenceDeleted()
    {
        await Api.DeleteExampleSentence(_entryId, _senseId, _exampleSentenceId);
        await Api.RemoveTranslation(_entryId, _senseId, _exampleSentenceId, Guid.NewGuid());
    }

    [Fact]
    public async Task DeletePartOfSpeech_AlreadyDeleted()
    {
        var partOfSpeech = await Api.CreatePartOfSpeech(new PartOfSpeech { Id = Guid.NewGuid(), Name = { { "en", "test" } } });
        await Api.DeletePartOfSpeech(partOfSpeech.Id);
        await Api.DeletePartOfSpeech(partOfSpeech.Id);
        (await Api.GetPartOfSpeech(partOfSpeech.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DeletePublication_AlreadyDeleted()
    {
        var publication = await Api.CreatePublication(new Publication { Id = Guid.NewGuid(), Name = { { "en", "Pocket" } } });
        await Api.DeletePublication(publication.Id);
        await Api.DeletePublication(publication.Id);
        (await Api.GetPublication(publication.Id)).Should().BeNull();
    }

    [Fact]
    public async Task RemovePublication_PublicationDeleted()
    {
        var publication = await Api.CreatePublication(new Publication { Id = Guid.NewGuid(), Name = { { "en", "Pocket" } } });
        await Api.DeletePublication(publication.Id);
        await Api.RemovePublication(_entryId, publication.Id);
    }

    [Fact]
    public async Task RemovePublication_EntryDeleted()
    {
        var publication = await Api.CreatePublication(new Publication { Id = Guid.NewGuid(), Name = { { "en", "Pocket" } } });
        await Api.DeleteEntry(_entryId);
        await Api.RemovePublication(_entryId, publication.Id);
    }

    [Fact]
    public async Task DeleteSemanticDomain_AlreadyDeleted()
    {
        var semanticDomain = await Api.CreateSemanticDomain(new SemanticDomain { Id = Guid.NewGuid(), Code = "9.9.9", Name = { { "en", "test" } } });
        await Api.DeleteSemanticDomain(semanticDomain.Id);
        await Api.DeleteSemanticDomain(semanticDomain.Id);
        (await Api.GetSemanticDomain(semanticDomain.Id)).Should().BeNull();
    }

    [Fact]
    public async Task RemoveSemanticDomainFromSense_NotOnSense()
    {
        var semanticDomain = await Api.CreateSemanticDomain(new SemanticDomain { Id = Guid.NewGuid(), Code = "9.9.9", Name = { { "en", "test" } } });
        await Api.RemoveSemanticDomainFromSense(_senseId, semanticDomain.Id);
    }

    [Fact]
    public async Task RemoveSemanticDomainFromSense_SenseDeleted()
    {
        var semanticDomain = await Api.CreateSemanticDomain(new SemanticDomain { Id = Guid.NewGuid(), Code = "9.9.9", Name = { { "en", "test" } } });
        await Api.DeleteSense(_entryId, _senseId);
        await Api.RemoveSemanticDomainFromSense(_senseId, semanticDomain.Id);
    }

    [Fact]
    public async Task DeleteComplexFormType_AlreadyDeleted()
    {
        var complexFormType = await Api.CreateComplexFormType(new ComplexFormType { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } });
        await Api.DeleteComplexFormType(complexFormType.Id);
        await Api.DeleteComplexFormType(complexFormType.Id);
        (await Api.GetComplexFormType(complexFormType.Id)).Should().BeNull();
    }

    [Fact]
    public async Task RemoveComplexFormType_EntryDeleted()
    {
        var complexFormType = await Api.CreateComplexFormType(new ComplexFormType { Id = Guid.NewGuid(), Name = new() { { "en", "test" } } });
        await Api.DeleteEntry(_entryId);
        await Api.RemoveComplexFormType(_entryId, complexFormType.Id);
    }
}
