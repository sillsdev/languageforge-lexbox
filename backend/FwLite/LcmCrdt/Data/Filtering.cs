using System.Linq.Expressions;
using System.Reflection;
using Gridify;
using MiniLcm.Filtering;

namespace LcmCrdt.Data;

public static class Filtering
{
    public static IQueryable<Entry> WhereExemplar(
        this IQueryable<Entry> query,
        WritingSystemId ws,
        string exemplar)
    {
        return query.Where(e => e.Headword(ws).StartsWith(exemplar));
    }

    public static IQueryable<Entry> SearchFilter(IQueryable<Entry> entries, IQueryable<MorphType> morphTypes, string query, bool matchDiacritics)
    {
        return from entry in entries
               join mt in morphTypes on entry.MorphType equals mt.Kind into mtGroup
               from mt in mtGroup.DefaultIfEmpty()
               where entry.SearchHeadwords(mt.Prefix, mt.Postfix, query, matchDiacritics) // CitationForm.SearchValue would be redundant
                     || entry.LexemeForm.SearchValue(query, matchDiacritics)
                     || entry.Senses.Any(s => s.Gloss.SearchValue(query, matchDiacritics))
               select entry;
    }

    /// <summary>
    /// Applies a Gridify filter with the string semantics FwData gets from running it in .NET:
    /// case-sensitive unless the value ends in /i, which ignores case for any script.
    /// </summary>
    public static IQueryable<Entry> WhereGridifyFilter(this IQueryable<Entry> query, string filter, IGridifyMapper<Entry> mapper)
    {
        if (string.IsNullOrWhiteSpace(filter)) return query;
        var predicate = GridifyIgnoreCase.Rewrite(
            new GridifyQuery { Filter = filter }.GetFilteringExpression(mapper), typeof(SqlHelpers));
        return query.Where((Expression<Func<Entry, bool>>)new StringMethodRewriter().Visit(predicate));
    }

    private class StringMethodRewriter : ExpressionVisitor
    {
        private static readonly Dictionary<MethodInfo, MethodInfo> Replacements = new()
        {
            [typeof(string).GetMethod(nameof(string.ToLower), [])!] =
                typeof(SqlHelpers).GetMethod(nameof(SqlHelpers.ToLowerCurrentCulture))!,
            [typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!] =
                typeof(SqlHelpers).GetMethod(nameof(SqlHelpers.ContainsOrdinal))!,
            [typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!] =
                typeof(SqlHelpers).GetMethod(nameof(SqlHelpers.StartsWithCurrentCulture))!,
            [typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!] =
                typeof(SqlHelpers).GetMethod(nameof(SqlHelpers.EndsWithCurrentCulture))!,
        };

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            var visited = (MethodCallExpression)base.VisitMethodCall(node);
            return visited.Object is not null && Replacements.TryGetValue(visited.Method, out var replacement)
                ? Expression.Call(replacement, [visited.Object, .. visited.Arguments])
                : visited;
        }
    }
}
