namespace LcmStore;

internal static class Ordering
{
    /// <summary>
    /// Gives each item of a list an order, changing as few as possible, because a changed order is a change to sync and
    /// can undo someone else's.
    /// </summary>
    /// <param name="current">The order each item has now, or null for a new item.</param>
    public static double[] Assign(IReadOnlyList<double?> current)
    {
        var result = new double[current.Count];
        var kept = LongestIncreasing(current);
        var i = 0;
        while (i < current.Count)
        {
            if (kept.Contains(i))
            {
                result[i] = current[i]!.Value;
                i++;
                continue;
            }
            var end = i;
            while (end < current.Count && !kept.Contains(end)) end++;
            double? before = i == 0 ? null : result[i - 1];
            double? after = end == current.Count ? null : current[end]!.Value;
            var count = end - i;
            var step = before is not null && after is not null ? (after.Value - before.Value) / (count + 1) : 1;
            var start = before ?? (after is null ? 0 : after.Value - count - 1);
            for (; i < end; i++) result[i] = start + step * (count - (end - i) + 1);
        }
        return IsIncreasing(result) ? result : [.. Enumerable.Range(1, current.Count).Select(n => (double)n)];
    }

    // Also false when there was no room left between two orders.
    private static bool IsIncreasing(double[] orders)
    {
        for (var i = 1; i < orders.Length; i++)
        {
            if (!(orders[i] > orders[i - 1])) return false;
        }
        return true;
    }

    /// <summary>The indexes of the most items that are already in the right order.</summary>
    private static HashSet<int> LongestIncreasing(IReadOnlyList<double?> values)
    {
        // tails[n] is the index of the lowest value that ends an increasing run of n + 1 items
        var tails = new List<int>();
        var previous = new int[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not { } value) continue;
            int low = 0, high = tails.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (values[tails[middle]] < value) low = middle + 1;
                else high = middle;
            }
            previous[i] = low == 0 ? -1 : tails[low - 1];
            if (low == tails.Count) tails.Add(i);
            else tails[low] = i;
        }

        var result = new HashSet<int>();
        for (var i = tails.Count == 0 ? -1 : tails[^1]; i >= 0; i = previous[i]) result.Add(i);
        return result;
    }
}
