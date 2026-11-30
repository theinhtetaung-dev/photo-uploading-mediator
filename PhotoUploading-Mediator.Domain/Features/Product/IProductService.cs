namespace PhotoUploading_Mediator.Domain.Features.Product
{
    public interface IProductService
    {
        Task<Result<ProductResModel>> CreateProductAsync(
            ProductCreateReqModel reqModel,
            CancellationToken cancellationToken = default);
        Task<Result<string>> DeleteProductAsync(
            int productId,
            CancellationToken cancellationToken = default);
        Result<List<ProductResModel>> GetAllProduct();
        Task<Result<ProductResModel>> GetProductByIdAsync(int productId);
        Task<Result<ProductResModel>> UpdateProductAsync(
            int productId,
            ProductUpdateReqModel reqModel,
            CancellationToken cancellationToken = default);
    }
}
