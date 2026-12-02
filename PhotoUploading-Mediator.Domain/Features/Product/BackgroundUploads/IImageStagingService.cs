using Microsoft.AspNetCore.Http;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public interface IImageStagingService
{
    Task<Result<StagedPhoto>> StageAsync(IFormFile file, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string stagingId, CancellationToken cancellationToken);
    Task DeleteAsync(string stagingId, CancellationToken cancellationToken);
    Task CleanupExpiredAsync(IReadOnlySet<string> protectedStagingIds, CancellationToken cancellationToken);
}
