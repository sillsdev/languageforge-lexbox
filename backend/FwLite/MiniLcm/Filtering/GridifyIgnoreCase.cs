using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace MiniLcm.Filtering;

/// <summary>
/// Gridify reads a trailing /i as <c>field.ToLower()</c> compared with the lowercased value.
/// Lowercasing misses case pairs that don't round-trip: "Σ" lowercases to "σ", never "ς", and "ẞ" to
/// "ß". So comparisons on a lowercased field are rewritten to a case-insensitive collation, the one
/// search uses when it matches diacritics. Unlike an ordinal comparison, it keeps an accent in
/// decomposed text from being split off, so "cafe" doesn't match "café".
/// </summary>
public static class GridifyIgnoreCase
{
    private static readonly CompareInfo Collation = CultureInfo.InvariantCulture.CompareInfo;

    public static bool EqualsIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && Collation.Compare(s, value, CompareOptions.IgnoreCase) == 0;

    public static bool ContainsIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && Collation.IndexOf(s, value, CompareOptions.IgnoreCase) >= 0;

    public static bool StartsWithIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && Collation.IsPrefix(s, value, CompareOptions.IgnoreCase);

    public static bool EndsWithIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && Collation.IsSuffix(s, value, CompareOptions.IgnoreCase);

    /// <param name="helpers">
    /// A type with static methods named like this class's, such as this class, or one whose methods
    /// a query provider can translate.
    /// </param>
    public static Expression<Func<T, bool>> Rewrite<T>(Expression<Func<T, bool>> predicate, Type helpers) =>
        (Expression<Func<T, bool>>)new Rewriter(helpers).Visit(predicate);

    private sealed class Rewriter(Type helpers) : ExpressionVisitor
    {
        private static readonly MethodInfo ToLower = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;

        private readonly MethodInfo _equals = Helper(helpers, nameof(EqualsIgnoreCase));

        private readonly Dictionary<MethodInfo, MethodInfo> _partialMatches = new()
        {
            [StringMethod(nameof(string.Contains))] = Helper(helpers, nameof(ContainsIgnoreCase)),
            [StringMethod(nameof(string.StartsWith))] = Helper(helpers, nameof(StartsWithIgnoreCase)),
            [StringMethod(nameof(string.EndsWith))] = Helper(helpers, nameof(EndsWithIgnoreCase)),
        };

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (LoweredField(node.Object) is { } field && _partialMatches.TryGetValue(node.Method, out var helper))
                return Expression.Call(helper, Visit(field), Visit(node.Arguments[0]));
            return base.VisitMethodCall(node);
        }

        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType is ExpressionType.Equal or ExpressionType.NotEqual && LoweredField(node.Left) is { } field)
            {
                Expression equal = Expression.Call(_equals, Visit(field), Visit(node.Right));
                return node.NodeType == ExpressionType.Equal ? equal : Expression.Not(equal);
            }
            return base.VisitBinary(node);
        }

        private static Expression? LoweredField(Expression? expression) =>
            expression is MethodCallExpression { Object: { } field } call && call.Method == ToLower ? field : null;

        private static MethodInfo StringMethod(string name) => typeof(string).GetMethod(name, [typeof(string)])!;

        private static MethodInfo Helper(Type type, string name) =>
            type.GetMethod(name, [typeof(string), typeof(string)])
            ?? throw new ArgumentException($"{type.Name} has no {name}(string, string)", nameof(helpers));
    }
}
