using Microsoft.EntityFrameworkCore;
using MediatR;
using Microsoft.Extensions.Logging;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;
using PhotoUploading_Mediator.Domain.Features.UploadNotifications;
using System;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public class ProductService : IProductService
{
    private readonly AppDbContext _dbContext;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly IImageStagingService _stagingService;
    private readonly IPublisher _publisher;
    private readonly ILogger<ProductService> _logger;
    private readonly IUploadNotificationDescriptor? _notificationDescriptor;

    public ProductService(
        AppDbContext dbContext,
        ICloudinaryService cloudinaryService,
        IImageStagingService stagingService,
        IPublisher publisher,
        ILogger<ProductService> logger,
        IUploadNotificationDescriptor? notificationDescriptor = null)
    {
        _dbContext = dbContext;
        _cloudinaryService = cloudinaryService;
        _stagingService = stagingService;
        _publisher = publisher;
        _logger = logger;
        _notificationDescriptor = notificationDescriptor;
    }


    public async Task<Result<ProductResModel>> CreateProductAsync(
        ProductCreateReqModel reqModel,
        CancellationToken cancellationToken = default)
    {
        string? stagingId = null;
        try
        {
            var stagingResult = await _stagingService.StageAsync(reqModel.Photo, cancellationToken);
            if (!stagingResult.IsSuccess || stagingResult.Data is null)
            {
                return CreateStagingFailureResult(stagingResult);
            }

            var stagedPhoto = stagingResult.Data;
            stagingId = stagedPhoto.StagingId;
            var operationId = Guid.NewGuid();
            var product = CreatePendingProduct(reqModel, stagedPhoto, operationId);
            await _dbContext.TblProducts.AddAsync(product);
            await _dbContext.SaveChangesAsync(cancellationToken);

            try
            {
                await _publisher.Publish(new ProductPhotoUploadRequested(
                    product.ProductId,
                    operationId,
                    stagedPhoto.StagingId,
                    stagedPhoto.FileName,
                    stagedPhoto.ContentType), cancellationToken);
            }
            catch (Exception enqueueException)
            {
                product.ImageUploadStatus = ImageUploadStatus.Failed;
                product.ImageStagingId = null;
                product.ImageFileName = null;
                product.ImageContentType = null;
                await _dbContext.SaveChangesAsync(CancellationToken.None);
                await _stagingService.DeleteAsync(stagedPhoto.StagingId, CancellationToken.None);
                _logger.LogError(
                    enqueueException,
                    "Could not enqueue photo for product {ProductId}, operation {OperationId}",
                    product.ProductId,
                    operationId);
                return Result<ProductResModel>.Failure("The product was created, but its photo could not be queued.");
            }

            _logger.LogInformation(
                "Created product {ProductId} with pending photo operation {OperationId}",
                product.ProductId,
                operationId);
            return Result<ProductResModel>.Success(MapProduct(product), "Product created; photo upload is pending.");
        }
        catch (Exception ex)
        {
            if (stagingId is not null)
            {
                await _stagingService.DeleteAsync(stagingId, CancellationToken.None);
            }

            return Result<ProductResModel>.SystemError(ex.Message);
        }

    }

    public async Task<Result<ProductResModel>> GetProductByIdAsync(int productId)
    {
        try
        {
            var model = await _dbContext.TblProducts.FirstOrDefaultAsync(x => x.ProductId == productId);

            if (model == null)
            {
                return Result<ProductResModel>.NotFound("Product not found");
            }

            return Result<ProductResModel>.Success(MapProduct(model));

        }
        catch (Exception ex)
        {
            return Result<ProductResModel>.SystemError(ex.Message);
        }

    }

    public Result<List<ProductResModel>> GetAllProduct()
    {
        try
        {
            var models = _dbContext.TblProducts.AsNoTracking().ToList().Select(MapProduct).ToList();

            if (models.Count == 0)
            {
                return Result<List<ProductResModel>>.NotFound("No products found");
            }

            return Result<List<ProductResModel>>.Success(models);
        }
        catch (Exception ex)
        {
            return Result<List<ProductResModel>>.SystemError(ex.Message);
        }

    }
    public async Task<Result<ProductResModel>> UpdateProductAsync(
        int productId,
        ProductUpdateReqModel reqModel,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var product = await _dbContext.TblProducts.FirstOrDefaultAsync(x => x.ProductId == productId);
            if (product == null)
            {
                return Result<ProductResModel>.NotFound("Product not found");
            }

            if (reqModel.Photo is not null)
            {
                product.ImageUploadOperationId = Guid.NewGuid();
                product.ImageUploadStatus = ImageUploadStatus.Processing;
                await _dbContext.SaveChangesAsync(cancellationToken);

                await using var photoStream = reqModel.Photo.OpenReadStream();
                var uploadResult = await _cloudinaryService.UploadPhotoAsync(
                    photoStream,
                    reqModel.Photo.FileName,
                    reqModel.Photo.ContentType,
                    cancellationToken);
                if (!uploadResult.IsSuccess || uploadResult.Data is null)
                {
                    product.ImageUploadStatus = ImageUploadStatus.Failed;
                    await _dbContext.SaveChangesAsync(cancellationToken);
                    return CreateUploadFailureResult(uploadResult);
                }

                product.ImageUrl = uploadResult.Data.ImageUrl;
                product.ImagePublicId = uploadResult.Data.PublicId;
                product.ImageUploadStatus = ImageUploadStatus.Completed;
            }

            product.ProductName = reqModel.ProductName;
            product.Description = reqModel.Description;
            product.Price = reqModel.Price;
            product.StockQuantity = reqModel.StockQuantity;
            product.IsActive = reqModel.IsActive;
            product.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);
            return Result<ProductResModel>.Success(MapProduct(product));
        }
        catch (Exception ex)
        {
            return Result<ProductResModel>.SystemError(ex.Message);
        }
    }

    public async Task<Result<string>> DeleteProductAsync(
        int productId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var product = await _dbContext.TblProducts.FirstOrDefaultAsync(x => x.ProductId == productId);
            if (product == null)
            {
                return Result<string>.NotFound("Product not found");
            }
            _dbContext.TblProducts.Remove(product);
            await _dbContext.SaveChangesAsync(cancellationToken);

            if (product.ImageStagingId is not null)
            {
                await _stagingService.DeleteAsync(product.ImageStagingId, cancellationToken);
            }

            if (product.ImagePublicId is not null)
            {
                var deletion = await _cloudinaryService.DeletePhotoAsync(product.ImagePublicId, cancellationToken);
                if (!deletion.IsSuccess)
                {
                    _logger.LogWarning(
                        "Product {ProductId} was deleted but Cloudinary image {PublicId} cleanup failed: {Message}",
                        productId,
                        product.ImagePublicId,
                        deletion.Message);
                }
            }
            return Result<string>.Success("Product deleted successfully");
        }
        catch (Exception ex)
        {
            return Result<string>.SystemError(ex.Message);
        }
    }

    private static Result<ProductResModel> CreateUploadFailureResult(
        Result<PhotoUploadResponseModel> uploadResult)
    {
        return uploadResult.Status switch
        {
            ResultStatus.ValidationError => Result<ProductResModel>.ValidationError(uploadResult.Message),
            ResultStatus.SystemError => Result<ProductResModel>.SystemError(uploadResult.Message),
            _ => Result<ProductResModel>.Failure(uploadResult.Message)
        };
    }

    private static Result<ProductResModel> CreateStagingFailureResult(Result<StagedPhoto> stagingResult)
    {
        return stagingResult.Status switch
        {
            ResultStatus.ValidationError => Result<ProductResModel>.ValidationError(stagingResult.Message),
            ResultStatus.SystemError => Result<ProductResModel>.SystemError(stagingResult.Message),
            _ => Result<ProductResModel>.Failure(stagingResult.Message)
        };
    }

    private static TblProduct CreatePendingProduct(
        ProductCreateReqModel request,
        StagedPhoto photo,
        Guid operationId)
    {
        return new TblProduct
        {
            ProductName = request.ProductName,
            Description = request.Description,
            Price = request.Price,
            StockQuantity = request.StockQuantity,
            ImageUploadStatus = ImageUploadStatus.Pending,
            ImageUploadOperationId = operationId,
            ImageStagingId = photo.StagingId,
            ImageFileName = photo.FileName,
            ImageContentType = photo.ContentType,
            IsActive = request.IsActive,
            CreatedAt = DateTime.UtcNow
        };
    }

    private ProductResModel MapProduct(TblProduct product)
    {
        UploadNotificationInfo? notificationInfo = null;
        if (product.ImageUploadOperationId is Guid operationId
            && _notificationDescriptor is not null
            && product.ImageUploadStatus is ImageUploadStatus.Pending or ImageUploadStatus.Processing)
        {
            notificationInfo = _notificationDescriptor.Describe(operationId);
        }

        return new ProductResModel
        {
            ProductId = product.ProductId,
            ProductName = product.ProductName,
            Description = product.Description,
            Price = product.Price,
            StockQuantity = product.StockQuantity,
            ImageUrl = product.ImageUrl,
            ImagePublicId = product.ImagePublicId,
            ImageUploadStatus = product.ImageUploadStatus,
            ImageUploadOperationId = product.ImageUploadOperationId,
            UploadNotification = notificationInfo,
            IsActive = product.IsActive
        };
    }
}
