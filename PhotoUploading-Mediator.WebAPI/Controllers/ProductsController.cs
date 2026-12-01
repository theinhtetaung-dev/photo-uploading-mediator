
using Microsoft.AspNetCore.Mvc;
using PhotoUploading_Mediator.Domain;
using PhotoUploading_Mediator.Domain.Features.Product;

namespace PhotoUploading_Mediator.WebAPI.Controllers;

[Route("api/[controller]")]
[ApiController]
public class ProductsController : ControllerBase
{
    private readonly IProductService _productService;

    public ProductsController(IProductService productService)
    {
        _productService = productService;
    }

    private IActionResult HandleResult<T>(Result<T> result)
    {
        return result.Status switch
        {
            ResultStatus.Success => Ok(result),
            ResultStatus.NotFound => NotFound(result),
            ResultStatus.ValidationError => BadRequest(result),
            ResultStatus.Failure => BadRequest(result),
            ResultStatus.SystemError => StatusCode(500, result),
            _ => StatusCode(500, result)
        };
    }

    [HttpPost]
    public async Task<IActionResult> CreateProduct(
        [FromForm] ProductCreateReqModel reqModel,
        CancellationToken cancellationToken)
    {
        var result = await _productService.CreateProductAsync(reqModel, cancellationToken);
        return result.IsSuccess && result.Data is not null
            ? CreatedAtAction(nameof(GetProductById), new { id = result.Data.ProductId }, result)
            : HandleResult(result);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetProductById(int id)
    {
        var result = await _productService.GetProductByIdAsync(id);
        return HandleResult(result);
    }

    [HttpGet]
    public IActionResult GetAllProducts()
    {
        var result = _productService.GetAllProduct();
        return HandleResult(result);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateProduct(
        int id,
        [FromForm] ProductUpdateReqModel reqModel,
        CancellationToken cancellationToken)
    {
        var result = await _productService.UpdateProductAsync(id, reqModel, cancellationToken);
        return HandleResult(result);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProduct(int id, CancellationToken cancellationToken)
    {
        var result = await _productService.DeleteProductAsync(id, cancellationToken);
        return HandleResult(result);
    }
}
