namespace LcmCrdt.Tests.MiniLcmTests;

public class SearchExtraFieldsTests : SearchExtraFieldsTestsBase
{
    private readonly MiniLcmApiFixture _fixture = new();

    protected override async Task<IMiniLcmApi> NewApi()
    {
        await _fixture.InitializeAsync();
        return _fixture.Api;
    }

    [Fact]
    public async Task InterruptibleRead_StopsWhenCancelled_AndLeavesTheConnectionUsable()
    {
        var factory = _fixture.GetService<LcmCrdt.Data.MiniLcmRepositoryFactory>();
        using var cancel = new CancellationTokenSource();
        await using (var repo = await factory.CreateRepoAsync())
        {
            //a read that could never finish: only the token stops it
            var endless = repo.Interruptible(cancel.Token, async () =>
            {
                await using var command = repo.Connection.CreateCommand();
                command.CommandText = "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n) SELECT count(*) FROM n";
                cancel.CancelAfter(50);
                return await command.ExecuteScalarAsync();
            });
            await FluentActions.Awaiting(() => endless.WaitAsync(TimeSpan.FromSeconds(30))).Should().ThrowAsync<OperationCanceledException>();
        }

        //the handle went back to the pool without the progress handler: the next read is not stopped
        (await _fixture.Api.CountEntries()).Should().BeGreaterThan(0);
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _fixture.DisposeAsync();
    }
}
