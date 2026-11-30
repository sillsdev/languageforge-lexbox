using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LcmCrdt.Utils;

public static class EfExtensions
{
    public static bool CausedByUniqueConstraintViolation(this DbUpdateException e)
    {
        //19 is a unique constraint violation per https://sqlite.org/rescode.html#constraint
        if (e.InnerException is SqliteException { SqliteErrorCode: 19 }) return true;
        if (e.InnerException is DbUpdateException innerException)
        {
            return innerException.CausedByUniqueConstraintViolation();
        }
        return false;
    }

    public static async Task<T> InReadTransaction<T>(this DatabaseFacade database, Func<Task<T>> read)
    {
        await using var transaction = await database.BeginReadTransaction();
        return await read();
    }

    /// <summary>
    /// Queries until disposal all read one snapshot of the database. Deferred, so it doesn't take the write lock:
    /// in WAL mode writers carry on, in rollback-journal mode a writer waits until it ends.
    /// Inside an existing transaction the queries just run in that.
    /// </summary>
    public static async Task<IAsyncDisposable> BeginReadTransaction(this DatabaseFacade database)
    {
        if (database.CurrentTransaction is not null) return NoTransaction.Instance;
        await database.OpenConnectionAsync();
        try
        {
            //not database.BeginTransaction: that issues BEGIN IMMEDIATE, which takes the write lock
            var transaction = ((SqliteConnection)database.GetDbConnection()).BeginTransaction(deferred: true);
            try
            {
                await database.UseTransactionAsync(transaction);
            }
            catch
            {
                await transaction.DisposeAsync();
                throw;
            }
            return new ReadTransaction(database, transaction);
        }
        catch
        {
            await database.CloseConnectionAsync();
            throw;
        }
    }

    private sealed class ReadTransaction(DatabaseFacade database, SqliteTransaction transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await database.UseTransactionAsync(null);
                //UseTransaction opened the connection once more
                await database.CloseConnectionAsync();
            }
            finally
            {
                await transaction.DisposeAsync();
                await database.CloseConnectionAsync();
            }
        }
    }

    private sealed class NoTransaction : IAsyncDisposable
    {
        public static readonly NoTransaction Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
