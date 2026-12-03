using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using OrderManagement.Application.Abstractions;
using OrderManagement.Application.Orders.CreateOrder;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;
using OrderManagement.Domain.Products;

namespace OrderManagement.UnitTests.Application;

public class CreateOrderHandlerTests
{
    private const string Customer = "CUST-1001";
    private const string Key = "key-123";

    private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
    private readonly IProductRepository _products = Substitute.For<IProductRepository>();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));
    private readonly CreateOrderHandler _handler;

    public CreateOrderHandlerTests()
    {
        _handler = new CreateOrderHandler(
            _orders,
            _products,
            _unitOfWork,
            new CreateOrderCommandValidator(),
            _clock,
            NullLogger<CreateOrderHandler>.Instance);

        GivenCatalog(
            new Product("PROD-001", "Mouse", 50m, 10),
            new Product("PROD-002", "Cable", 50m, 10));
        _products.TryReserveStockAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private static CreateOrderCommand Command(string? key = Key, params CreateOrderItem[] items) =>
        new(Customer, items.Length > 0 ? items : [new("PROD-001", 2), new("PROD-002", 1)], key);

    private void GivenCatalog(params Product[] products) =>
        _products.GetByIdsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(products.ToDictionary(p => p.Id));

    [Fact]
    public async Task Creates_order_with_backend_prices_and_reserves_stock()
    {
        var result = await _handler.HandleAsync(Command(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Replayed.Should().BeFalse();
        result.Value.Order.TotalAmount.Should().Be(150m);
        result.Value.Order.Status.Should().Be(OrderStatus.Pending);
        result.Value.Order.Items.Should().BeEquivalentTo(
        [
            new { ProductId = "PROD-001", Quantity = 2, UnitPrice = 50m, Subtotal = 100m },
            new { ProductId = "PROD-002", Quantity = 1, UnitPrice = 50m, Subtotal = 50m },
        ]);

        _orders.Received(1).Add(Arg.Is<Order>(o => o.IdempotencyKey == Key && o.CustomerId == Customer));
        await _products.Received(1).TryReserveStockAsync("PROD-001", 2, Arg.Any<CancellationToken>());
        await _products.Received(1).TryReserveStockAsync("PROD-002", 1, Arg.Any<CancellationToken>());
        _unitOfWork.Committed.Should().BeTrue();
    }

    [Fact]
    public async Task Merges_repeated_products_into_one_line()
    {
        var result = await _handler.HandleAsync(
            Command(Key, new("PROD-001", 1), new("PROD-001", 2)),
            CancellationToken.None);

        result.Value.Order.Items.Should().ContainSingle().Which.Quantity.Should().Be(3);
        await _products.Received(1).TryReserveStockAsync("PROD-001", 3, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Requires_idempotency_key(string? key)
    {
        var result = await _handler.HandleAsync(Command(key), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Validation);
        result.Error.Details.Should().ContainKey(nameof(CreateOrderCommand.IdempotencyKey));
        _orders.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task Rejects_order_without_items()
    {
        var result = await _handler.HandleAsync(new CreateOrderCommand(Customer, [], Key), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Validation);
        result.Error.Details.Should().ContainKey(nameof(CreateOrderCommand.Items));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1001)]
    public async Task Rejects_invalid_quantities(int quantity)
    {
        var result = await _handler.HandleAsync(Command(Key, new CreateOrderItem("PROD-001", quantity)), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public async Task Unknown_product_is_unprocessable_and_reserves_nothing()
    {
        var result = await _handler.HandleAsync(
            Command(Key, new("PROD-001", 1), new("PROD-404", 1)),
            CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Unprocessable);
        result.Error.Details!["productIds"].Should().Equal("PROD-404");
        await _products.DidNotReceiveWithAnyArgs().TryReserveStockAsync(default!, default, default);
    }

    [Fact]
    public async Task Insufficient_stock_is_a_conflict_and_reserves_nothing()
    {
        var result = await _handler.HandleAsync(Command(Key, new CreateOrderItem("PROD-001", 11)), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Conflict);
        result.Error.Code.Should().Be("order.insufficient_stock");
        await _products.DidNotReceiveWithAnyArgs().TryReserveStockAsync(default!, default, default);
    }

    [Fact]
    public async Task Failed_atomic_reservation_rolls_back_without_creating_the_order()
    {
        // Stock looked sufficient, but a concurrent order took it before our reservation.
        _products.TryReserveStockAsync("PROD-002", 1, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _handler.HandleAsync(Command(), CancellationToken.None);

        result.Error!.Code.Should().Be("order.insufficient_stock");
        _unitOfWork.RolledBack.Should().BeTrue();
        _unitOfWork.SaveChangesCalls.Should().Be(0);
        _orders.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task Retried_request_returns_the_original_order_without_side_effects()
    {
        var first = await _handler.HandleAsync(Command(), CancellationToken.None);
        var stored = _orders.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Order>().Single();
        _orders.GetByIdempotencyKeyAsync(Customer, Key, Arg.Any<CancellationToken>()).Returns(stored);
        _products.ClearReceivedCalls();

        var retry = await _handler.HandleAsync(Command(), CancellationToken.None);

        retry.Value.Replayed.Should().BeTrue();
        retry.Value.Order.Id.Should().Be(first.Value.Order.Id);
        await _products.DidNotReceiveWithAnyArgs().TryReserveStockAsync(default!, default, default);
    }

    [Fact]
    public async Task Same_key_with_different_payload_is_rejected()
    {
        await _handler.HandleAsync(Command(), CancellationToken.None);
        var stored = _orders.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Order>().Single();
        _orders.GetByIdempotencyKeyAsync(Customer, Key, Arg.Any<CancellationToken>()).Returns(stored);

        var result = await _handler.HandleAsync(Command(Key, new CreateOrderItem("PROD-001", 5)), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Unprocessable);
        result.Error.Code.Should().Be("order.idempotency_key_reused");
    }

    [Fact]
    public async Task Concurrent_duplicate_that_loses_the_race_returns_the_winning_order()
    {
        // Both requests passed the idempotency check; the unique index rejects the second insert.
        var winner = Order.Create(
            Customer,
            Key,
            CreateOrderHandler.ComputeRequestHash(Customer, [("PROD-001", 2), ("PROD-002", 1)]),
            [new OrderLine("PROD-001", 2, 50m), new OrderLine("PROD-002", 1, 50m)],
            _clock.GetUtcNow().UtcDateTime);
        _orders.GetByIdempotencyKeyAsync(Customer, Key, Arg.Any<CancellationToken>()).Returns(null, winner);
        _unitOfWork.ThrowOnSave = new PersistenceConflictException("unique violation");

        var result = await _handler.HandleAsync(Command(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Replayed.Should().BeTrue();
        result.Value.Order.Id.Should().Be(winner.Id);
        _unitOfWork.RolledBack.Should().BeTrue();
    }
}
