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
    public const string ToLowerCurrentCultureFunction = "toLowerCurrentCulture";
    public const string ContainsOrdinalFunction = "containsOrdinal";
    public const string StartsWithCurrentCultureFunction = "startsWithCurrentCulture";
    public const string EndsWithCurrentCultureFunction = "endsWithCurrentCulture";
    public const string EqualsIgnoreCaseFunction = "equalsIgnoreCase";
    public const string ContainsIgnoreCaseFunction = "containsIgnoreCase";
    public const string StartsWithIgnoreCaseFunction = "startsWithIgnoreCase";
    public const string EndsWithIgnoreCaseFunction = "endsWithIgnoreCase";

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

        sqliteConnection.CreateFunction(ToLowerCurrentCultureFunction,
            (string? str) => str is null ? null : SqlHelpers.ToLowerCurrentCulture(str));

        sqliteConnection.CreateFunction(ContainsOrdinalFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)SqlHelpers.ContainsOrdinal(str, value));

        sqliteConnection.CreateFunction(StartsWithCurrentCultureFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)SqlHelpers.StartsWithCurrentCulture(str, value));

        sqliteConnection.CreateFunction(EndsWithCurrentCultureFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)SqlHelpers.EndsWithCurrentCulture(str, value));

        sqliteConnection.CreateFunction(EqualsIgnoreCaseFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)GridifyIgnoreCase.EqualsIgnoreCase(str, value));

        sqliteConnection.CreateFunction(ContainsIgnoreCaseFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)GridifyIgnoreCase.ContainsIgnoreCase(str, value));

        sqliteConnection.CreateFunction(StartsWithIgnoreCaseFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)GridifyIgnoreCase.StartsWithIgnoreCase(str, value));

        sqliteConnection.CreateFunction(EndsWithIgnoreCaseFunction,
            (string? str, string? value) => str is null || value is null ? null : (bool?)GridifyIgnoreCase.EndsWithIgnoreCase(str, value));
    }

    private delegate T CharsFunc<out T>(ReadOnlySpan<char> source, ReadOnlySpan<char> search, bool matchDiacritics);

    private static T WithChars<T>(byte[] str, byte[] value, bool matchDiacritics, CharsFunc<T> func)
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
            return func(source, search, matchDiacritics);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }
}
