using Shop.BuildingBlocks;
using Shop.Ordering;

namespace Shop.Tests;

public sealed class OrderTests
{
    private static Order NewOrder() =>
        Order.Place("alice", "Kyiv", [new OrderItem(Guid.NewGuid(), "Mug", 9.5m, 2)], DateTimeOffset.UtcNow);

    [Fact]
    public void New_order_is_placed_with_total_from_lines()
    {
        var order = NewOrder();

        Assert.Equal(OrderStatus.Placed, order.Status);
        Assert.Equal(19m, order.Total);
    }

    [Fact]
    public void Order_cannot_be_confirmed_before_stock_is_reserved()
    {
        var order = NewOrder();

        Assert.Throws<DomainException>(order.Confirm);
    }

    [Fact]
    public void Confirmed_order_cannot_be_cancelled()
    {
        var order = NewOrder();
        order.MarkReserved();
        order.Confirm();

        Assert.Throws<DomainException>(() => order.Cancel("too late"));
    }

    [Fact]
    public void Order_without_items_is_invalid() =>
        Assert.Throws<DomainValidationException>(() => Order.Place("alice", "Kyiv", [], DateTimeOffset.UtcNow));
}
