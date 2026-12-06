using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain.Features.UploadNotifications;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public sealed class ProductPhotoUploadRequestedHandler(
    IProductPhotoUploadQueue queue,
    ILogger<ProductPhotoUploadRequestedHandler> logger)
    : INotificationHandler<ProductPhotoUploadRequested>
{
    public async Task Handle(ProductPhotoUploadRequested notification, CancellationToken cancellationToken)
    {
        await queue.EnqueueAsync(new ProductPhotoUploadJob(
            notification.ProductId,
            notification.OperationId,
            notification.StagingId,
            notification.FileName,
            notification.ContentType), cancellationToken);

        logger.LogInformation(
            "Enqueued product photo upload for product {ProductId}, operation {OperationId}",
            notification.ProductId,
            notification.OperationId);
    }
}

public sealed class ProductPhotoUploadedHandler(
    AppDbContext dbContext,
    ILogger<ProductPhotoUploadedHandler> logger,
    IUploadStatusNotifier? statusNotifier = null)
    : INotificationHandler<ProductPhotoUploaded>
{
    public async Task Handle(ProductPhotoUploaded notification, CancellationToken cancellationToken)
    {
        var product = await dbContext.TblProducts.FirstOrDefaultAsync(
            item => item.ProductId == notification.ProductId,
            cancellationToken);

        if (product is null || product.ImageUploadOperationId != notification.OperationId)
        {
            throw new StaleProductPhotoUploadException(
                $"Product photo operation {notification.OperationId} is no longer current.");
        }

        product.ImageUrl = notification.SecureUrl;
        product.ImagePublicId = notification.PublicId;
        product.ImageUploadStatus = ImageUploadStatus.Completed;
        product.ImageStagingId = null;
        product.ImageFileName = null;
        product.ImageContentType = null;
        product.UpdatedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Persisted uploaded photo metadata for product {ProductId}, operation {OperationId}",
            notification.ProductId,
            notification.OperationId);

        if (statusNotifier is not null)
        {
            await UploadNotificationHelper.NotifySafelyAsync(
                statusNotifier,
                new UploadStatusNotification(
                    notification.ProductId,
                    notification.OperationId,
                    ImageUploadStatus.Completed,
                    notification.SecureUrl,
                    notification.PublicId,
                    ErrorMessage: null,
                    DateTime.UtcNow),
                logger,
                cancellationToken);
        }
    }
}

public sealed class ProductPhotoUploadFailedHandler(
    AppDbContext dbContext,
    ILogger<ProductPhotoUploadFailedHandler> logger,
    IUploadStatusNotifier? statusNotifier = null)
    : INotificationHandler<ProductPhotoUploadFailed>
{
    public async Task Handle(ProductPhotoUploadFailed notification, CancellationToken cancellationToken)
    {
        var product = await dbContext.TblProducts.FirstOrDefaultAsync(
            item => item.ProductId == notification.ProductId
                && item.ImageUploadOperationId == notification.OperationId,
            cancellationToken);
        if (product is null)
        {
            return;
        }

        product.ImageUploadStatus = ImageUploadStatus.Failed;
        product.ImageStagingId = null;
        product.ImageFileName = null;
        product.ImageContentType = null;
        product.UpdatedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogError(
            "Product photo upload failed for product {ProductId}, operation {OperationId}: {Reason}",
            notification.ProductId,
            notification.OperationId,
            notification.Reason);

        if (statusNotifier is not null)
        {
            await UploadNotificationHelper.NotifySafelyAsync(
                statusNotifier,
                new UploadStatusNotification(
                    notification.ProductId,
                    notification.OperationId,
                    ImageUploadStatus.Failed,
                    product.ImageUrl,
                    product.ImagePublicId,
                    notification.Reason,
                    DateTime.UtcNow),
                logger,
                cancellationToken);
        }
    }
}

internal static class UploadNotificationHelper
{
    internal static async Task NotifySafelyAsync(
        IUploadStatusNotifier notifier,
        UploadStatusNotification payload,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            await notifier.NotifyAsync(payload, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Never let delivery channel errors roll back persisted upload state.
            logger.LogWarning(
                ex,
                "Failed to dispatch {Provider} status notification for product {ProductId}, operation {OperationId}",
                notifier.Provider,
                payload.ProductId,
                payload.OperationId);
        }
    }
}
