using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Gridify;

namespace MiniLcm.Filtering;

/// <summary>
/// String matching for Gridify filters, the same on every backend.
/// </summary>
/// <remarks>
/// Text is compared code unit by code unit, so only case is ever ignored, never variants like "ʰ"
/// and "h". A match can't end before a combining mark, since in decomposed text that would split a
/// letter from its accent: "cafe" doesn't match "café".
///
/// Gridify reads a trailing /i as <c>field.ToLower()</c> compared with the lowercased value.
/// Lowercasing misses case pairs that don't round-trip, such as "ς" for "Σ" and "ß" for "ẞ", so those
/// comparisons fold case on both sides instead.
/// </remarks>
public static class GridifyStringMatch
{
    public static bool EqualsIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && Fold(s) == Fold(value);

    public static bool ContainsIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && ContainsMatchCase(Fold(s), Fold(value));

    public static bool StartsWithIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && StartsWithMatchCase(Fold(s), Fold(value));

    public static bool EndsWithIgnoreCase(string? s, string? value) =>
        s is not null && value is not null && EndsWithMatchCase(Fold(s), Fold(value));

    public static bool ContainsMatchCase(string? s, string? value)
    {
        if (s is null || value is null) return false;
        for (var i = s.IndexOf(value, StringComparison.Ordinal); i >= 0; i = s.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            if (EndsLetter(s, i + value.Length)) return true;
        }
        return false;
    }

    public static bool StartsWithMatchCase(string? s, string? value) =>
        s is not null && value is not null && s.StartsWith(value, StringComparison.Ordinal) && EndsLetter(s, value.Length);

    public static bool EndsWithMatchCase(string? s, string? value) =>
        s is not null && value is not null && s.EndsWith(value, StringComparison.Ordinal);

    /// <summary>
    /// Simple case folding: uppercasing maps "ς" and "σ" to "Σ", and lowercasing maps "ẞ" to "ß".
    /// Combining marks stay as they are: the iota subscript in decomposed "ᾳ" would otherwise
    /// uppercase to a separate "Ι".
    /// </summary>
    private static string Fold(string s)
    {
        var folded = new StringBuilder(s.Length);
        Span<char> buffer = stackalloc char[2];
        foreach (var rune in s.EnumerateRunes())
        {
            var result = IsMark(rune) ? rune : Rune.ToLowerInvariant(Rune.ToUpperInvariant(rune));
            folded.Append(buffer[..result.EncodeToUtf16(buffer)]);
        }
        return folded.ToString();
    }

    private static bool EndsLetter(string s, int index)
    {
        if (index >= s.Length) return true;
        Rune.DecodeFromUtf16(s.AsSpan(index), out var next, out _);
        return !IsMark(next);
    }

    private static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>
    /// Builds the predicate for a Gridify filter, with its string comparisons done by this class's matching.
    /// </summary>
    /// <param name="helpers">
    /// A type with static methods named like this class's, such as this class, or one whose methods
    /// a query provider can translate.
    /// </param>
    public static Expression<Func<T, bool>> GetFilteringExpression<T>(string filter, IGridifyMapper<T> mapper, Type helpers) =>
        (Expression<Func<T, bool>>)new Rewriter(helpers).Visit(new GridifyQuery { Filter = filter }.GetFilteringExpression(mapper));

    private sealed class Rewriter(Type helpers) : ExpressionVisitor
    {
        private static readonly MethodInfo ToLower = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;

        private readonly MethodInfo _equalsIgnoreCase = Helper(helpers, nameof(EqualsIgnoreCase));

        private readonly Dictionary<MethodInfo, (MethodInfo MatchCase, MethodInfo IgnoreCase)> _partialMatches = new()
        {
            [StringMethod(nameof(string.Contains))] =
                (Helper(helpers, nameof(ContainsMatchCase)), Helper(helpers, nameof(ContainsIgnoreCase))),
            [StringMethod(nameof(string.StartsWith))] =
                (Helper(helpers, nameof(StartsWithMatchCase)), Helper(helpers, nameof(StartsWithIgnoreCase))),
            [StringMethod(nameof(string.EndsWith))] =
                (Helper(helpers, nameof(EndsWithMatchCase)), Helper(helpers, nameof(EndsWithIgnoreCase))),
        };

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Object is null || !_partialMatches.TryGetValue(node.Method, out var helper))
                return base.VisitMethodCall(node);
            return LoweredField(node.Object) is { } field
                ? Expression.Call(helper.IgnoreCase, Visit(field), Visit(node.Arguments[0]))
                : Expression.Call(helper.MatchCase, Visit(node.Object), Visit(node.Arguments[0]));
        }

        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType is ExpressionType.Equal or ExpressionType.NotEqual && LoweredField(node.Left) is { } field)
            {
                Expression equal = Expression.Call(_equalsIgnoreCase, Visit(field), Visit(node.Right));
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
