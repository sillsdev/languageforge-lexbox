namespace LcmStore.Tests;

public class OrderingTests
{
    [Fact]
    public void ANewListIsNumbered() => Ordering.Assign([null, null, null]).Should().Equal(1, 2, 3);

    [Fact]
    public void AnEmptyListIsFine() => Ordering.Assign([]).Should().BeEmpty();

    [Fact]
    public void NewItemsGoBetweenTheOthers() => Ordering.Assign([null, 1, null, 2, null]).Should().Equal(0, 1, 1.5, 2, 3);

    [Fact]
    public void OnlyTheMovedItemChanges() => Ordering.Assign([3, 1, 2]).Should().Equal(0, 1, 2);

    [Fact]
    public void AnItemWithoutRoomRenumbersTheList()
    {
        var next = Math.BitIncrement(1.0);
        Ordering.Assign([1, null, next]).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void EqualOrdersAreTakenApart() => Ordering.Assign([1, 1, 1]).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();

    [Fact]
    public void AnyListEndsUpInOrder()
    {
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var current = Enumerable.Range(0, random.Next(20)).Select(_ => random.Next(4) == 0 ? (double?)null : random.Next(15)).ToList();
            var result = Ordering.Assign(current);
            result.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems().And.HaveCount(current.Count);
        }
    }
}
