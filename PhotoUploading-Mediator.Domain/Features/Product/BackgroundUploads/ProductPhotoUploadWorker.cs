using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;
using PhotoUploading_Mediator.Domain.Features.UploadNotifications;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public sealed class ProductPhotoUploadWorker(
    IProductPhotoUploadQueue queue,
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundPhotoUploadOptions> options,
    ILogger<ProductPhotoUploadWorker> logger) : BackgroundService
{
    private readonly BackgroundPhotoUploadOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Product photo upload worker started");

        await ReconcileInterruptedJobsAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            ProductPhotoUploadJob job;
            try
            {
                job = await queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await ProcessJobSafelyAsync(job, stoppingToken);
        }

        logger.LogInformation("Product photo upload worker stopped");
    }

    private async Task ProcessJobSafelyAsync(
        ProductPhotoUploadJob job,
        CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staging = scope.ServiceProvider.GetRequiredService<IImageStagingService>();
        var cloudinary = scope.ServiceProvider.GetRequiredService<ICloudinaryService>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
        var statusNotifier = scope.ServiceProvider.GetService<IUploadStatusNotifier>();

        logger.LogInformation(
            "Processing product photo for product {ProductId}, operation {OperationId}",
            job.ProductId,
            job.OperationId);

        try
        {
            var product = await dbContext.TblProducts.FirstOrDefaultAsync(
                item => item.ProductId == job.ProductId,
                stoppingToken);
            if (product is null || product.ImageUploadOperationId != job.OperationId)
            {
                await staging.DeleteAsync(job.StagingId, stoppingToken);
                logger.LogWarning(
                    "Skipped stale product photo job for product {ProductId}, operation {OperationId}",
                    job.ProductId,
                    job.OperationId);
                return;
            }

            if (product.ImageUploadStatus == ImageUploadStatus.Completed)
            {
                await staging.DeleteAsync(job.StagingId, stoppingToken);
                return;
            }

            product.ImageUploadStatus = ImageUploadStatus.Processing;
            product.UpdatedAt = DateTime.UtcNow;
            await dbContext.SaveChangesAsync(stoppingToken);

            if (statusNotifier is not null)
            {
                await UploadNotificationHelper.NotifySafelyAsync(
                    statusNotifier,
                    new UploadStatusNotification(
                        job.ProductId,
                        job.OperationId,
                        ImageUploadStatus.Processing,
                        product.ImageUrl,
                        product.ImagePublicId,
                        ErrorMessage: null,
                        DateTime.UtcNow),
                    logger,
                    stoppingToken);
            }

            Result<PhotoUploadResponseModel>? uploadResult = null;
            for (var attempt = 1; attempt <= _options.MaxRetryAttempts; attempt++)
            {
                await using var stream = await staging.OpenReadAsync(job.StagingId, stoppingToken);
                uploadResult = await cloudinary.UploadPhotoAsync(
                    stream,
                    job.FileName,
                    job.ContentType,
                    stoppingToken);

                if (uploadResult.IsSuccess || uploadResult.Status != ResultStatus.SystemError
                    || attempt == _options.MaxRetryAttempts)
                {
                    break;
                }

                logger.LogWarning(
                    "Retrying product photo upload for product {ProductId}, operation {OperationId}, attempt {Attempt}",
                    job.ProductId,
                    job.OperationId,
                    attempt + 1);
                await Task.Delay(TimeSpan.FromSeconds(_options.RetryDelaySeconds), stoppingToken);
            }

            if (uploadResult?.IsSuccess != true || uploadResult.Data is null)
            {
                await publisher.Publish(new ProductPhotoUploadFailed(
                    job.ProductId,
                    job.OperationId,
                    uploadResult?.Message ?? "Photo upload failed."), stoppingToken);
                await staging.DeleteAsync(job.StagingId, stoppingToken);
                return;
            }

            logger.LogInformation(
                "Cloudinary upload succeeded for product {ProductId}, operation {OperationId}, public ID {PublicId}",
                job.ProductId,
                job.OperationId,
                uploadResult.Data.PublicId);

            try
            {
                await publisher.Publish(new ProductPhotoUploaded(
                    job.ProductId,
                    job.OperationId,
                    uploadResult.Data.PublicId,
                    uploadResult.Data.ImageUrl), stoppingToken);
            }
            catch (Exception persistenceException) when (persistenceException is not OperationCanceledException)
            {
                var compensation = await cloudinary.DeletePhotoAsync(
                    uploadResult.Data.PublicId,
                    CancellationToken.None);
                if (!compensation.IsSuccess)
                {
                    logger.LogError(
                        "Could not remove orphaned Cloudinary image {PublicId}: {Message}",
                        uploadResult.Data.PublicId,
                        compensation.Message);
                }

                throw;
            }

            await staging.DeleteAsync(job.StagingId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "Product photo job interrupted for product {ProductId}, operation {OperationId}",
                job.ProductId,
                job.OperationId);
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Product photo job failed for product {ProductId}, operation {OperationId}",
                job.ProductId,
                job.OperationId);

            try
            {
                await publisher.Publish(new ProductPhotoUploadFailed(
                    job.ProductId,
                    job.OperationId,
                    ex.Message), CancellationToken.None);
                await staging.DeleteAsync(job.StagingId, CancellationToken.None);
            }
            catch (Exception failureException)
            {
                logger.LogError(
                    failureException,
                    "Could not persist terminal failure for product {ProductId}, operation {OperationId}",
                    job.ProductId,
                    job.OperationId);
            }
        }
    }

    private async Task ReconcileInterruptedJobsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staging = scope.ServiceProvider.GetRequiredService<IImageStagingService>();

        var recoverable = await dbContext.TblProducts
            .Where(item => (item.ImageUploadStatus == ImageUploadStatus.Pending
                    || item.ImageUploadStatus == ImageUploadStatus.Processing)
                && item.ImageUploadOperationId != null
                && item.ImageStagingId != null
                && item.ImageFileName != null
                && item.ImageContentType != null)
            .ToListAsync(cancellationToken);

        var protectedIds = recoverable
            .Select(item => item.ImageStagingId!)
            .ToHashSet(StringComparer.Ordinal);
        await staging.CleanupExpiredAsync(protectedIds, cancellationToken);

        foreach (var product in recoverable)
        {
            try
            {
                await using var stream = await staging.OpenReadAsync(product.ImageStagingId!, cancellationToken);
                await queue.EnqueueAsync(new ProductPhotoUploadJob(
                    product.ProductId,
                    product.ImageUploadOperationId!.Value,
                    product.ImageStagingId!,
                    product.ImageFileName!,
                    product.ImageContentType!), cancellationToken);

                logger.LogInformation(
                    "Recovered product photo job for product {ProductId}, operation {OperationId}",
                    product.ProductId,
                    product.ImageUploadOperationId);
            }
            catch (FileNotFoundException)
            {
                product.ImageUploadStatus = ImageUploadStatus.Failed;
                product.ImageStagingId = null;
                product.ImageFileName = null;
                product.ImageContentType = null;
                logger.LogError(
                    "Staged image is missing for product {ProductId}, operation {OperationId}",
                    product.ProductId,
                    product.ImageUploadOperationId);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
