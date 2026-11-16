namespace PhotoUploading_Mediator.Domain.Features.Product
{
    public interface IProductService
    {
        Task<Result<ProductResModel>> CreateProductAsync(ProductCreateReqModel reqModel);
        Task<Result<string>> DeleteProductAsync(int productId);
        Result<List<ProductResModel>> GetAllProduct();
        Task<Result<ProductResModel>> GetProductByIdAsync(int productId);
        Task<Result<ProductResModel>> UpdateProductAsync(int productId, ProductUpdateReqModel reqModel);
    }
}