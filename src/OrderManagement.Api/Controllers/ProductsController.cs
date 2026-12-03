using Microsoft.AspNetCore.Mvc;
using OrderManagement.Application.Products;

namespace OrderManagement.Api.Controllers;

[ApiController]
[Route("api/products")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class ProductsController : ControllerBase
{
    /// <summary>Lists the product catalog with current prices and stock (helper for trying the API).</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ProductDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromServices] IProductQueries queries, CancellationToken cancellationToken) =>
        Ok(await queries.ListAsync(cancellationToken));
}
