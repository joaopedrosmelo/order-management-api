using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;

namespace OrderManagement.IntegrationTests;

public sealed class OpenApiTests
{
    [Fact]
    public async Task Swagger_document_describes_all_order_endpoints_and_api_key_security()
    {
        using var baseFactory = new ApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b => b.UseSetting("Swagger:Enabled", "true"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/swagger/v1/swagger.json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        paths.TryGetProperty("/api/orders", out var orders).Should().BeTrue();
        orders.TryGetProperty("post", out _).Should().BeTrue();
        orders.TryGetProperty("get", out _).Should().BeTrue();
        paths.TryGetProperty("/api/orders/{id}", out _).Should().BeTrue();
        paths.TryGetProperty("/api/orders/{id}/cancel", out _).Should().BeTrue();
        document.RootElement.GetProperty("components").GetProperty("securitySchemes")
            .TryGetProperty("ApiKey", out _).Should().BeTrue();
    }
}
