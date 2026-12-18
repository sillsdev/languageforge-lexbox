using System.Buffers;
using System.Data.Common;
using System.Globalization;
using System.Text;
using LinqToDB.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MiniLcm.Filtering;
using StringExtensions = MiniLcm.Culture.StringExtensions;

namespace LcmCrdt.Data;

public class CustomSqliteFunctionInterceptor : IDbConnectionInterceptor, IConnectionInterceptor
{
    public const string ContainsFunction = "contains";
    public const string StartsWithFunction = "startsWith";
    public const string HeadwordMatchRankFunction = "headwordMatchRank";
    public const string MatchesTextFunction = "matchesText";

    public void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ConnectionOpened(connection);
    }

    public Task ConnectionOpenedAsync(DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        ConnectionOpened(connection);
        return Task.CompletedTask;
    }

    public void ConnectionOpening(LinqToDB.Interceptors.ConnectionEventData eventData, DbConnection connection)
    {
        // We register the function after connection opens, not before
    }

    public Task ConnectionOpeningAsync(LinqToDB.Interceptors.ConnectionEventData eventData, DbConnection connection, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public void ConnectionOpened(LinqToDB.Interceptors.ConnectionEventData eventData, DbConnection connection)
    {
        ConnectionOpened(connection);
    }

    public Task ConnectionOpenedAsync(LinqToDB.Interceptors.ConnectionEventData eventData, DbConnection connection, CancellationToken cancellationToken)
    {
        ConnectionOpened(connection);
        return Task.CompletedTask;
    }

    private void ConnectionOpened(DbConnection connection)
    {
        if (connection is SqliteConnection sqliteConnection)
        {
            RegisterCustomFunctions(sqliteConnection);
        }
    }

    public static void RegisterCustomFunctions(SqliteConnection sqliteConnection)
    {
        sqliteConnection.CreateFunction(ContainsFunction,
            (byte[]? str, byte[]? value, bool matchDiacritics) =>
                str is not null && value is not null && WithChars(str, value, matchDiacritics,
                    static (source, search, matchDiacritics) => CultureInfo.InvariantCulture.CompareInfo
                        .IndexOf(source, search, StringExtensions.DiacriticMatchOptions(matchDiacritics)) >= 0));

        sqliteConnection.CreateFunction(StartsWithFunction,
            (byte[]? str, byte[]? value, bool matchDiacritics) =>
                str is not null && value is not null && WithChars(str, value, matchDiacritics,
                    static (source, search, matchDiacritics) => CultureInfo.InvariantCulture.CompareInfo
                        .IsPrefix(source, search, StringExtensions.DiacriticMatchOptions(matchDiacritics))));

        sqliteConnection.CreateFunction(HeadwordMatchRankFunction,
            (byte[]? str, byte[]? value, bool matchDiacritics) =>
                str is null || value is null
                    ? StringExtensions.NoHeadwordMatch
                    : WithChars(str, value, matchDiacritics, StringExtensions.HeadwordMatchRank));

        sqliteConnection.CreateFunction(MatchesTextFunction,
            (byte[]? str, byte[]? value, int comparison, int options) =>
                str is not null && value is not null && WithChars(str, value, (comparison, options),
                    static (source, search, arg) =>
                        TextFilter.Matches(source, search, (TextComparison)arg.comparison, (CompareOptions)arg.options)));
    }

    private delegate T CharsFunc<in TArg, out T>(ReadOnlySpan<char> source, ReadOnlySpan<char> search, TArg arg);

    private static T WithChars<TArg, T>(byte[] str, byte[] value, TArg arg, CharsFunc<TArg, T> func)
    {
        const int maxStackChars = 512;
        var sourceLength = Encoding.UTF8.GetCharCount(str);
        var length = sourceLength + Encoding.UTF8.GetCharCount(value);
        // a long field (e.g. a big gloss) must not blow the stack
        char[]? rented = null;
        var buffer = length <= maxStackChars
            ? stackalloc char[maxStackChars]
            : rented = ArrayPool<char>.Shared.Rent(length);
        try
        {
            var source = buffer[..sourceLength];
            var search = buffer[sourceLength..length];
            Encoding.UTF8.GetChars(str, source);
            Encoding.UTF8.GetChars(value, search);
            return func(source, search, arg);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }
}
