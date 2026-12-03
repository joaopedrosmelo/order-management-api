using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using OrderManagement.Application.Abstractions;
using OrderManagement.Application.Orders;
using OrderManagement.Application.Orders.Events;
using OrderManagement.Application.Orders.Queries;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;

namespace OrderManagement.UnitTests.Application;

public class QueryHandlerTests
{
    private readonly IOrderQueries _queries = Substitute.For<IOrderQueries>();

    [Theory]
    [InlineData(null, 1, 20)]
    [InlineData("CUST-1", 0, 20)]
    [InlineData("CUST-1", 1, 0)]
    [InlineData("CUST-1", 1, 101)]
    public async Task List_rejects_invalid_parameters(string? customerId, int page, int pageSize)
    {
        var handler = new ListCustomerOrdersHandler(_queries, new ListCustomerOrdersQueryValidator());

        var result = await handler.HandleAsync(new ListCustomerOrdersQuery(customerId, page, pageSize), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.Validation);
        await _queries.DidNotReceiveWithAnyArgs().ListByCustomerAsync(default!, default, default, default);
    }

    [Fact]
    public async Task List_returns_requested_page()
    {
        var page = new PagedResult<OrderSummaryDto>([], 2, 10, 15);
        _queries.ListByCustomerAsync("CUST-1", 2, 10, Arg.Any<CancellationToken>()).Returns(page);
        var handler = new ListCustomerOrdersHandler(_queries, new ListCustomerOrdersQueryValidator());

        var result = await handler.HandleAsync(new ListCustomerOrdersQuery("CUST-1", 2, 10), CancellationToken.None);

        result.Value.Should().BeSameAs(page);
        result.Value.TotalPages.Should().Be(2);
    }

    [Fact]
    public async Task Get_unknown_order_is_not_found()
    {
        var result = await new GetOrderByIdHandler(_queries).HandleAsync(new GetOrderByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.Error!.Type.Should().Be(ErrorType.NotFound);
    }
}

public class ProcessOrderOnOrderCreatedTests
{
    private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 27, 14, 0, 0, TimeSpan.Zero));

    private ProcessOrderOnOrderCreated Handler() =>
        new(_orders, _clock, NullLogger<ProcessOrderOnOrderCreated>.Instance);

    private Order GivenOrder()
    {
        var order = Order.Create("CUST-1", "key", "hash", [new OrderLine("PROD-001", 1, 10m)], _clock.GetUtcNow().UtcDateTime);
        _orders.GetByIdAsync(order.Id, Arg.Any<CancellationToken>()).Returns(order);
        return order;
    }

    [Fact]
    public async Task Confirms_pending_order()
    {
        var order = GivenOrder();

        await Handler().HandleAsync(new OrderCreatedEvent(order.Id, "CUST-1", 10m, order.CreatedAt), CancellationToken.None);

        order.Status.Should().Be(OrderStatus.Confirmed);
    }

    [Fact]
    public async Task Redelivered_event_for_cancelled_order_is_ignored()
    {
        var order = GivenOrder();
        order.Cancel(_clock.GetUtcNow().UtcDateTime);

        await Handler().HandleAsync(new OrderCreatedEvent(order.Id, "CUST-1", 10m, order.CreatedAt), CancellationToken.None);

        order.Status.Should().Be(OrderStatus.Cancelled);
    }
}
