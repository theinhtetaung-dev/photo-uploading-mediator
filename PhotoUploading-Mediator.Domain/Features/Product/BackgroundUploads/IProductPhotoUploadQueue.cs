namespace PhotoUploading_Mediator.Domain.Features.Product;

public interface IProductPhotoUploadQueue
{
    ValueTask EnqueueAsync(ProductPhotoUploadJob job, CancellationToken cancellationToken);
    ValueTask<ProductPhotoUploadJob> DequeueAsync(CancellationToken cancellationToken);
}
