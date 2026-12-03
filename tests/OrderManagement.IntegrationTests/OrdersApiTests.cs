using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderManagement.Application.Orders;
using OrderManagement.Application.Products;
using OrderManagement.Domain.Orders;
using OrderManagement.Infrastructure.Outbox;

namespace OrderManagement.IntegrationTests;

public sealed class OrdersApiTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public OrdersApiTests() => _client = _factory.CreateAuthenticatedClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static object ExampleOrder(string customerId = "CUST-1001") => new
    {
        customerId,
        items = new[]
        {
            new { productId = "PROD-001", quantity = 2 },
            new { productId = "PROD-002", quantity = 1 },
        },
    };

    private async Task<OrderDto> CreateOrderAsync(object? body = null, string? key = null)
    {
        var response = await _client.PostOrderAsync(body ?? ExampleOrder(), key ?? Guid.NewGuid().ToString());
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.ReadAsync<OrderDto>())!;
    }

    private async Task<int> StockOfAsync(string productId)
    {
        var products = await (await _client.GetAsync("/api/products")).ReadAsync<List<ProductDto>>();
        return products!.Single(p => p.Id == productId).StockQuantity;
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        return (await response.ReadAsync<JsonElement>())!;
    }

    [Fact]
    public async Task Create_returns_201_with_location_and_backend_calculated_total()
    {
        var response = await _client.PostOrderAsync(ExampleOrder(), Guid.NewGuid().ToString());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var order = await response.ReadAsync<OrderDto>();
        order!.CustomerId.Should().Be("CUST-1001");
        order.Status.Should().Be(OrderStatus.Pending);
        order.TotalAmount.Should().Be(150.00m);
        order.Items.Should().HaveCount(2);
        response.Headers.Location!.ToString().Should().EndWith($"/api/orders/{order.Id}");
        (await StockOfAsync("PROD-001")).Should().Be(98);
    }

    [Fact]
    public async Task Repeated_request_with_same_key_does_not_create_a_duplicate()
    {
        var key = Guid.NewGuid().ToString();
        var first = await _client.PostOrderAsync(ExampleOrder(), key);
        var retry = await _client.PostOrderAsync(ExampleOrder(), key);

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        retry.Headers.GetValues("Idempotent-Replayed").Should().Equal("true");
        (await retry.ReadAsync<OrderDto>())!.Id.Should().Be((await first.ReadAsync<OrderDto>())!.Id);

        var list = await (await _client.GetAsync("/api/orders?customerId=CUST-1001")).ReadAsync<PagedResult<OrderSummaryDto>>();
        list!.TotalCount.Should().Be(1);
        (await StockOfAsync("PROD-001")).Should().Be(98, "stock must be reserved only once");
    }

    [Fact]
    public async Task Same_key_with_different_payload_returns_422()
    {
        var key = Guid.NewGuid().ToString();
        await CreateOrderAsync(key: key);

        var response = await _client.PostOrderAsync(
            new { customerId = "CUST-1001", items = new[] { new { productId = "PROD-003", quantity = 1 } } },
            key);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ProblemAsync(response)).GetProperty("code").GetString().Should().Be("order.idempotency_key_reused");
    }

    [Fact]
    public async Task Missing_idempotency_key_returns_400()
    {
        var response = await _client.PostOrderAsync(ExampleOrder(), idempotencyKey: null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ProblemAsync(response)).GetProperty("errors").TryGetProperty("IdempotencyKey", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Order_without_items_returns_400()
    {
        var response = await _client.PostOrderAsync(
            new { customerId = "CUST-1001", items = Array.Empty<object>() },
            Guid.NewGuid().ToString());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Malformed_json_returns_400_without_internal_details()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/orders")
        {
            Content = new StringContent("{ \"customerId\": ", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("   at ");
    }

    [Fact]
    public async Task Insufficient_stock_returns_409_and_leaves_stock_untouched()
    {
        var response = await _client.PostOrderAsync(
            new
            {
                customerId = "CUST-1001",
                items = new[] { new { productId = "PROD-001", quantity = 1 }, new { productId = "PROD-004", quantity = 6 } },
            },
            Guid.NewGuid().ToString());

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await ProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be("order.insufficient_stock");
        (await StockOfAsync("PROD-001")).Should().Be(100);
        (await StockOfAsync("PROD-004")).Should().Be(5);
    }

    [Fact]
    public async Task Unknown_product_returns_422()
    {
        var response = await _client.PostOrderAsync(
            new { customerId = "CUST-1001", items = new[] { new { productId = "PROD-999", quantity = 1 } } },
            Guid.NewGuid().ToString());

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Get_returns_the_order_and_404_for_unknown_id()
    {
        var created = await CreateOrderAsync();

        var found = await _client.GetAsync($"/api/orders/{created.Id}");
        var missing = await _client.GetAsync($"/api/orders/{Guid.NewGuid()}");

        found.StatusCode.Should().Be(HttpStatusCode.OK);
        (await found.ReadAsync<OrderDto>()).Should().BeEquivalentTo(created);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ProblemAsync(missing)).GetProperty("code").GetString().Should().Be("order.not_found");
    }

    [Fact]
    public async Task List_paginates_customer_orders_newest_first()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await CreateOrderAsync(new { customerId = "CUST-PAGE", items = new[] { new { productId = "PROD-002", quantity = 1 } } })).Id);
        }

        await CreateOrderAsync(ExampleOrder("CUST-OTHER"));

        var page1 = await (await _client.GetAsync("/api/orders?customerId=CUST-PAGE&page=1&pageSize=2")).ReadAsync<PagedResult<OrderSummaryDto>>();
        var page3 = await (await _client.GetAsync("/api/orders?customerId=CUST-PAGE&page=3&pageSize=2")).ReadAsync<PagedResult<OrderSummaryDto>>();

        page1!.TotalCount.Should().Be(5);
        page1.TotalPages.Should().Be(3);
        page1.Items.Select(o => o.Id).Should().Equal(ids[4], ids[3]);
        page3!.Items.Select(o => o.Id).Should().Equal(ids[0]);
    }

    [Theory]
    [InlineData("/api/orders")]
    [InlineData("/api/orders?customerId=CUST-1&pageSize=500")]
    [InlineData("/api/orders?customerId=CUST-1&page=0")]
    public async Task List_with_invalid_parameters_returns_400(string url)
    {
        var response = await _client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cancel_pending_order_returns_cancelled_order_and_restores_stock()
    {
        var created = await CreateOrderAsync();

        var response = await _client.PostAsync($"/api/orders/{created.Id}/cancel", null);
        var again = await _client.PostAsync($"/api/orders/{created.Id}/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.ReadAsync<OrderDto>())!.Status.Should().Be(OrderStatus.Cancelled);
        again.StatusCode.Should().Be(HttpStatusCode.OK, "cancelling is idempotent");
        (await StockOfAsync("PROD-001")).Should().Be(100, "stock is returned exactly once");
    }

    [Fact]
    public async Task Cancel_shipped_order_returns_409()
    {
        var created = await CreateOrderAsync();
        await _factory.WithDbContextAsync(async db =>
        {
            var order = await db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == created.Id);
            order.Confirm(DateTime.UtcNow);
            order.Ship(DateTime.UtcNow);
            await db.SaveChangesAsync();
        });

        var response = await _client.PostAsync($"/api/orders/{created.Id}/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ProblemAsync(response)).GetProperty("code").GetString().Should().Be(OrderErrorCodes.NotCancellable);
    }

    [Fact]
    public async Task Cancel_unknown_order_returns_404()
    {
        var response = await _client.PostAsync($"/api/orders/{Guid.NewGuid()}/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Created_order_is_confirmed_asynchronously_through_the_outbox()
    {
        var created = await CreateOrderAsync();

        var processed = await _factory.WithScopeAsync(sp =>
            sp.GetRequiredService<OutboxProcessor>().ProcessPendingAsync(CancellationToken.None));

        processed.Should().BeGreaterThanOrEqualTo(1);
        var order = await (await _client.GetAsync($"/api/orders/{created.Id}")).ReadAsync<OrderDto>();
        order!.Status.Should().Be(OrderStatus.Confirmed);

        await _factory.WithDbContextAsync(async db =>
        {
            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            messages.Should().Contain(m => m.Type == nameof(OrderCreatedEvent) && m.ProcessedAt != null);
            messages.Should().Contain(m => m.Type == nameof(OrderConfirmedEvent), "state changes made by handlers also go through the outbox");
        });
    }

    [Fact]
    public async Task Requests_without_valid_api_key_return_401()
    {
        using var anonymous = _factory.CreateClient();
        using var wrongKey = _factory.CreateClient();
        wrongKey.DefaultRequestHeaders.Add("X-Api-Key", "wrong");

        (await anonymous.GetAsync("/api/products")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await wrongKey.GetAsync("/api/products")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
