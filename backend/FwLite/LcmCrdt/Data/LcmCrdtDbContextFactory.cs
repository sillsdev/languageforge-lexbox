using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SIL.Harmony.Config;

namespace LcmCrdt.Data;

/// <summary>
/// Lets everything a scope writes go in one database transaction, although each write uses its own
/// <see cref="LcmCrdtDbContext"/>. So several commits are stored, or none.
/// </summary>
public class ScopeTransaction
{
    internal SqliteTransaction? Current { get; private set; }
    public bool IsActive => Current is not null;

    /// <summary>Takes the write lock. The transaction is rolled back when <paramref name="write"/> throws.</summary>
    public async Task Run(string dbPath, Func<Task> write)
    {
        if (IsActive) throw new InvalidOperationException("The scope already has a transaction");
        await using var connection = new SqliteConnection(LcmCrdtKernel.DbConnectionString(dbPath));
        await connection.OpenAsync();
        await using var transaction = connection.BeginTransaction();
        Current = transaction;
        try
        {
            await write();
            await transaction.CommitAsync();
        }
        finally
        {
            Current = null;
        }
    }
}

public class LcmCrdtDbContextFactory(
    DbContextOptions<LcmCrdtDbContext> options,
    IOptions<HarmonyConfig> harmonyConfig,
    ScopeTransaction scopeTransaction) : IDbContextFactory<LcmCrdtDbContext>
{
    public LcmCrdtDbContext CreateDbContext()
    {
        var context = new LcmCrdtDbContext(options, harmonyConfig);
        if (scopeTransaction.Current is not { } transaction) return context;
        context.Database.SetDbConnection(transaction.Connection);
        context.Database.UseTransaction(transaction);
        return context;
    }
}
