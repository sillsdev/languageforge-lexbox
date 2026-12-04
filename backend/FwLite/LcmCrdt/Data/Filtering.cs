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
    /// Applies a Gridify filter with the string matching FwData uses (see <see cref="GridifyStringMatch"/>),
    /// run in SQLite through custom functions.
    /// </summary>
    public static IQueryable<Entry> WhereGridifyFilter(this IQueryable<Entry> query, string filter, IGridifyMapper<Entry> mapper)
    {
        if (string.IsNullOrWhiteSpace(filter)) return query;
        var predicate = GridifyStringMatch.Rewrite(
            new GridifyQuery { Filter = filter }.GetFilteringExpression(mapper), typeof(SqlHelpers));
        return query.Where((Expression<Func<Entry, bool>>)new ToLowerRewriter().Visit(predicate));
    }

    /// <summary>
    /// Runs any ToLower that <see cref="GridifyStringMatch"/> leaves, such as for a /i value compared
    /// with &lt;, in .NET, since SQLite's lower() folds only ASCII.
    /// </summary>
    private class ToLowerRewriter : ExpressionVisitor
    {
        private static readonly MethodInfo ToLower = typeof(string).GetMethod(nameof(string.ToLower), [])!;

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            var visited = (MethodCallExpression)base.VisitMethodCall(node);
            return visited.Method == ToLower
                ? Expression.Call(typeof(SqlHelpers).GetMethod(nameof(SqlHelpers.ToLowerCurrentCulture))!, visited.Object!)
                : visited;
        }
    }
}
