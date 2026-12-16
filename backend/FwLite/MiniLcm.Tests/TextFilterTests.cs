using MiniLcm.Filtering;

namespace MiniLcm.Tests;

public class TextFilterTests
{
    [Fact]
    public void NoOperatorIsTheStartOfAnother()
    {
        var operators = TextFilter.Operators.ToArray();
        foreach (var op in operators)
        {
            operators.Where(other => other != op && other.StartsWith(op, StringComparison.Ordinal)).Should().BeEmpty();
        }
    }
}
