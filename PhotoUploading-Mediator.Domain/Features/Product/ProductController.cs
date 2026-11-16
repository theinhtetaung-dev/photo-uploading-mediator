
using Microsoft.AspNetCore.Mvc;
using PhotoUploading_Mediator.Domain;
using PhotoUploading_Mediator.Domain.Features.Product;

namespace PhotoUploading_Mediator.Api.Controllers;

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
    public async Task<IActionResult> CreateProduct(ProductCreateReqModel reqModel)
    {
        var result = await _productService.CreateProductAsync(reqModel);
        return HandleResult(result);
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
    public async Task<IActionResult> UpdateProduct(int id, ProductUpdateReqModel reqModel)
    {
        var result = await _productService.UpdateProductAsync(id, reqModel);
        return HandleResult(result);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProduct(int id)
    {
        var result = await _productService.DeleteProductAsync(id);
        return HandleResult(result);
    }
}
