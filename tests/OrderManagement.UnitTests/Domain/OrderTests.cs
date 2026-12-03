using FluentAssertions;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;

namespace OrderManagement.UnitTests.Domain;

public class OrderTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 14, 0, 0, DateTimeKind.Utc);

    private static Order CreateOrder(params OrderLine[] lines) =>
        Order.Create("CUST-1001", "key-1", "hash", lines.Length > 0 ? lines : [new OrderLine("PROD-001", 2, 50m)], Now);

    [Fact]
    public void Create_calculates_subtotals_and_total_from_unit_prices()
    {
        var order = CreateOrder(new OrderLine("PROD-001", 2, 50m), new OrderLine("PROD-002", 1, 50m));

        order.TotalAmount.Should().Be(150m);
        order.Items.Should().HaveCount(2);
        order.Items.Single(i => i.ProductId == "PROD-001").Subtotal.Should().Be(100m);
        order.Status.Should().Be(OrderStatus.Pending);
        order.CreatedAt.Should().Be(Now);
    }

    [Fact]
    public void Create_rounds_money_to_two_decimals()
    {
        var order = CreateOrder(new OrderLine("PROD-001", 3, 0.335m));

        order.Items[0].Subtotal.Should().Be(1.01m);
        order.TotalAmount.Should().Be(1.01m);
    }

    [Fact]
    public void Create_raises_order_created_event()
    {
        var order = CreateOrder();

        order.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<OrderCreatedEvent>()
            .Which.OrderId.Should().Be(order.Id);
    }

    [Fact]
    public void Create_without_items_throws()
    {
        var act = () => Order.Create("CUST-1001", "key-1", "hash", [], Now);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Create_with_duplicate_products_throws()
    {
        var act = () => CreateOrder(new OrderLine("PROD-001", 1, 10m), new OrderLine("PROD-001", 2, 10m));

        act.Should().Throw<DomainException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Create_with_invalid_quantity_throws(int quantity)
    {
        var act = () => CreateOrder(new OrderLine("PROD-001", quantity, 10m));

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Pending_order_can_be_cancelled()
    {
        var order = CreateOrder();
        order.ClearDomainEvents();

        var result = order.Cancel(Now.AddMinutes(1));

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(OrderStatus.Cancelled);
        order.UpdatedAt.Should().Be(Now.AddMinutes(1));
        order.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<OrderCancelledEvent>();
    }

    [Fact]
    public void Confirmed_order_can_be_cancelled()
    {
        var order = CreateOrder();
        order.Confirm(Now);

        order.Cancel(Now).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Shipped_order_cannot_be_cancelled()
    {
        var order = CreateOrder();
        order.Confirm(Now);
        order.Ship(Now);

        var result = order.Cancel(Now);

        result.IsFailure.Should().BeTrue();
        result.Error!.Type.Should().Be(ErrorType.Conflict);
        result.Error.Code.Should().Be(OrderErrorCodes.NotCancellable);
        order.Status.Should().Be(OrderStatus.Shipped);
    }

    [Fact]
    public void Delivered_order_cannot_be_cancelled()
    {
        var order = CreateOrder();
        order.Confirm(Now);
        order.Ship(Now);
        order.Deliver(Now);

        order.Cancel(Now).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Cancelled_order_cannot_be_cancelled_again()
    {
        var order = CreateOrder();
        order.Cancel(Now);

        order.Cancel(Now).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Only_pending_orders_can_be_confirmed()
    {
        var order = CreateOrder();

        order.Confirm(Now).IsSuccess.Should().BeTrue();
        order.Confirm(Now).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Status_changes_increment_the_version()
    {
        var order = CreateOrder();
        var initial = order.Version;

        order.Confirm(Now);
        order.Cancel(Now);

        order.Version.Should().Be(initial + 2);
    }
}
