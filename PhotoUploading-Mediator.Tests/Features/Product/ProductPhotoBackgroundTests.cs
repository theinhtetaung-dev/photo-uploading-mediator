using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain;
using PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;
using PhotoUploading_Mediator.Domain.Features.Product;
using Xunit;

namespace PhotoUploading_Mediator.Tests;

public sealed class ProductPhotoBackgroundTests
{
    [Fact]
    public async Task CreateProduct_PersistsPendingProduct_WithoutCallingCloudinary()
    {
        await using var dbContext = CreateDbContext();
        var cloudinary = new FakeCloudinaryService();
        var staging = new FakeStagingService();
        var publisher = new CapturingPublisher();
        var service = new ProductService(
            dbContext,
            cloudinary,
            staging,
            publisher,
            NullLogger<ProductService>.Instance);

        var result = await service.CreateProductAsync(new ProductCreateReqModel
        {
            ProductName = "Camera",
            Price = 100,
            StockQuantity = 2,
            Photo = CreateFormFile()
        });

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(ImageUploadStatus.Pending, result.Data.ImageUploadStatus);
        Assert.Null(result.Data.ImageUrl);
        Assert.Equal(0, cloudinary.UploadCount);
        Assert.IsType<ProductPhotoUploadRequested>(Assert.Single(publisher.Notifications));

        var saved = await dbContext.TblProducts.SingleAsync();
        Assert.Equal(ImageUploadStatus.Pending, saved.ImageUploadStatus);
        Assert.NotNull(saved.ImageUploadOperationId);
        Assert.Equal(FakeStagingService.StagingId, saved.ImageStagingId);
    }

    [Fact]
    public async Task RequestedHandler_EnqueuesIndependentJob()
    {
        var queue = new CapturingQueue();
        var handler = new ProductPhotoUploadRequestedHandler(
            queue,
            NullLogger<ProductPhotoUploadRequestedHandler>.Instance);
        var operationId = Guid.NewGuid();

        await handler.Handle(new ProductPhotoUploadRequested(
            12,
            operationId,
            FakeStagingService.StagingId,
            "photo.png",
            "image/png"), CancellationToken.None);

        Assert.NotNull(queue.Job);
        Assert.Equal(12, queue.Job.ProductId);
        Assert.Equal(operationId, queue.Job.OperationId);
    }

    [Fact]
    public async Task UploadedHandler_PersistsMetadataAndCompletedStatus()
    {
        await using var dbContext = CreateDbContext();
        var operationId = Guid.NewGuid();
        dbContext.TblProducts.Add(CreatePendingProduct(operationId));
        await dbContext.SaveChangesAsync();
        var handler = new ProductPhotoUploadedHandler(
            dbContext,
            NullLogger<ProductPhotoUploadedHandler>.Instance);

        await handler.Handle(new ProductPhotoUploaded(
            1,
            operationId,
            "products/one",
            "https://example.test/one.jpg"), CancellationToken.None);

        var product = await dbContext.TblProducts.SingleAsync();
        Assert.Equal(ImageUploadStatus.Completed, product.ImageUploadStatus);
        Assert.Equal("products/one", product.ImagePublicId);
        Assert.Equal("https://example.test/one.jpg", product.ImageUrl);
        Assert.Null(product.ImageStagingId);
    }

    [Fact]
    public async Task UploadedHandler_RejectsStaleOperation()
    {
        await using var dbContext = CreateDbContext();
        dbContext.TblProducts.Add(CreatePendingProduct(Guid.NewGuid()));
        await dbContext.SaveChangesAsync();
        var handler = new ProductPhotoUploadedHandler(
            dbContext,
            NullLogger<ProductPhotoUploadedHandler>.Instance);

        await Assert.ThrowsAsync<StaleProductPhotoUploadException>(() => handler.Handle(
            new ProductPhotoUploaded(1, Guid.NewGuid(), "stale", "https://example.test/stale.jpg"),
            CancellationToken.None));
    }

    [Fact]
    public async Task FailedHandler_SetsFailedAndClearsStagingMetadata()
    {
        await using var dbContext = CreateDbContext();
        var operationId = Guid.NewGuid();
        dbContext.TblProducts.Add(CreatePendingProduct(operationId));
        await dbContext.SaveChangesAsync();
        var handler = new ProductPhotoUploadFailedHandler(
            dbContext,
            NullLogger<ProductPhotoUploadFailedHandler>.Instance);

        await handler.Handle(new ProductPhotoUploadFailed(1, operationId, "network"), CancellationToken.None);

        var product = await dbContext.TblProducts.SingleAsync();
        Assert.Equal(ImageUploadStatus.Failed, product.ImageUploadStatus);
        Assert.Null(product.ImageStagingId);
    }

    [Fact]
    public async Task BoundedQueue_EnqueuesAndDequeuesJob()
    {
        var queue = new ProductPhotoUploadQueue(Options.Create(new BackgroundPhotoUploadOptions
        {
            QueueCapacity = 1,
            EnqueueTimeoutSeconds = 1
        }));
        var job = new ProductPhotoUploadJob(
            1,
            Guid.NewGuid(),
            FakeStagingService.StagingId,
            "photo.png",
            "image/png");

        await queue.EnqueueAsync(job, CancellationToken.None);
        var dequeued = await queue.DequeueAsync(CancellationToken.None);

        Assert.Equal(job, dequeued);
    }

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static FormFile CreateFormFile()
    {
        return new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "Photo", "photo.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        };
    }

    private static TblProduct CreatePendingProduct(Guid operationId)
    {
        return new TblProduct
        {
            ProductId = 1,
            ProductName = "Camera",
            Price = 100,
            StockQuantity = 2,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            ImageUploadStatus = ImageUploadStatus.Pending,
            ImageUploadOperationId = operationId,
            ImageStagingId = FakeStagingService.StagingId,
            ImageFileName = "photo.png",
            ImageContentType = "image/png"
        };
    }

    private sealed class CapturingPublisher : IPublisher
    {
        public List<INotification> Notifications { get; } = [];

        public Task Publish(object notification, CancellationToken cancellationToken = default)
        {
            Notifications.Add((INotification)notification);
            return Task.CompletedTask;
        }

        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCloudinaryService : ICloudinaryService
    {
        public int UploadCount { get; private set; }

        public Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
            IFormFile file,
            CancellationToken cancellationToken = default)
        {
            UploadCount++;
            return Task.FromResult(Result<PhotoUploadResponseModel>.Failure("Unexpected upload"));
        }

        public Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
            Stream stream,
            string fileName,
            string contentType,
            CancellationToken cancellationToken = default)
        {
            UploadCount++;
            return Task.FromResult(Result<PhotoUploadResponseModel>.Failure("Unexpected upload"));
        }

        public Task<Result<string>> DeletePhotoAsync(
            string publicId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Result<string>.Success(publicId));
        }
    }

    private sealed class FakeStagingService : IImageStagingService
    {
        public const string StagingId = "18a63218eb5f4ec495dad49e0be89c1a";

        public Task<Result<StagedPhoto>> StageAsync(IFormFile file, CancellationToken cancellationToken)
        {
            return Task.FromResult(Result<StagedPhoto>.Success(
                new StagedPhoto(StagingId, "photo.png", "image/png", file.Length)));
        }

        public Task<Stream> OpenReadAsync(string stagingId, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));

        public Task DeleteAsync(string stagingId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CleanupExpiredAsync(
            IReadOnlySet<string> protectedStagingIds,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class CapturingQueue : IProductPhotoUploadQueue
    {
        public ProductPhotoUploadJob? Job { get; private set; }

        public ValueTask EnqueueAsync(ProductPhotoUploadJob job, CancellationToken cancellationToken)
        {
            Job = job;
            return ValueTask.CompletedTask;
        }

        public ValueTask<ProductPhotoUploadJob> DequeueAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
