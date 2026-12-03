using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using OrderManagement.Application.Abstractions;
using OrderManagement.Application.Orders.CancelOrder;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;

namespace OrderManagement.UnitTests.Application;

public class CancelOrderHandlerTests
{
    private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
    private readonly IProductRepository _products = Substitute.For<IProductRepository>();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));
    private readonly CancelOrderHandler _handler;

    public CancelOrderHandlerTests() =>
        _handler = new CancelOrderHandler(_orders, _products, _unitOfWork, _clock, NullLogger<CancelOrderHandler>.Instance);

    private Order GivenOrder()
    {
        var order = Order.Create(
            "CUST-1001",
            "key",
            "hash",
            [new OrderLine("PROD-001", 2, 50m), new OrderLine("PROD-002", 1, 50m)],
            _clock.GetUtcNow().UtcDateTime);
        _orders.GetByIdAsync(order.Id, Arg.Any<CancellationToken>()).Returns(order);
        return order;
    }

    [Fact]
    public async Task Unknown_order_is_not_found()
    {
        var result = await _handler.HandleAsync(new CancelOrderCommand(Guid.NewGuid()), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.NotFound);
    }

    [Fact]
    public async Task Cancels_pending_order_and_releases_its_stock()
    {
        var order = GivenOrder();

        var result = await _handler.HandleAsync(new CancelOrderCommand(order.Id), CancellationToken.None);

        result.Value.Status.Should().Be(OrderStatus.Cancelled);
        await _products.Received(1).ReleaseStockAsync("PROD-001", 2, Arg.Any<CancellationToken>());
        await _products.Received(1).ReleaseStockAsync("PROD-002", 1, Arg.Any<CancellationToken>());
        _unitOfWork.SaveChangesCalls.Should().Be(1);
        _unitOfWork.Committed.Should().BeTrue();
    }

    [Fact]
    public async Task Cancelling_twice_is_idempotent_and_releases_stock_once()
    {
        var order = GivenOrder();
        await _handler.HandleAsync(new CancelOrderCommand(order.Id), CancellationToken.None);
        _products.ClearReceivedCalls();

        var second = await _handler.HandleAsync(new CancelOrderCommand(order.Id), CancellationToken.None);

        second.Value.Status.Should().Be(OrderStatus.Cancelled);
        await _products.DidNotReceiveWithAnyArgs().ReleaseStockAsync(default!, default, default);
    }

    [Fact]
    public async Task Shipped_order_cannot_be_cancelled()
    {
        var order = GivenOrder();
        order.Confirm(_clock.GetUtcNow().UtcDateTime);
        order.Ship(_clock.GetUtcNow().UtcDateTime);

        var result = await _handler.HandleAsync(new CancelOrderCommand(order.Id), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Conflict);
        result.Error.Code.Should().Be(OrderErrorCodes.NotCancellable);
        await _products.DidNotReceiveWithAnyArgs().ReleaseStockAsync(default!, default, default);
        _unitOfWork.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task Concurrent_modification_propagates_and_rolls_back()
    {
        var order = GivenOrder();
        _unitOfWork.ThrowOnSave = new ConcurrencyConflictException("changed");

        var act = () => _handler.HandleAsync(new CancelOrderCommand(order.Id), CancellationToken.None);

        await act.Should().ThrowAsync<ConcurrencyConflictException>();
        _unitOfWork.RolledBack.Should().BeTrue();
    }
}
