using System;
using System.Collections.Generic;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
namespace PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;

public sealed class CloudinaryService : ICloudinaryService
{
    private const long MaxFileSizeInBytes = 10 * 1024 * 1024;
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    private readonly Cloudinary _cloudinary;

    public CloudinaryService(IOptions<CloudinarySetting> options)
    {
        var setting = options.Value;
        _cloudinary = new Cloudinary(new Account(
            setting.CloudName,
            setting.ApiKey,
            setting.ApiSecret));
        _cloudinary.Api.Secure = true;
    }

    public async Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
        IFormFile file,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (file is null || file.Length == 0)
            {
                return Result<PhotoUploadResponseModel>.ValidationError("Please select an image to upload.");
            }

            if (file.Length > MaxFileSizeInBytes)
            {
                return Result<PhotoUploadResponseModel>.ValidationError("The image size must not exceed 10 MB.");
            }

            if (!AllowedContentTypes.Contains(file.ContentType))
            {
                return Result<PhotoUploadResponseModel>.ValidationError(
                    "Only JPEG, PNG, and WebP images are supported.");
            }

            await using var stream = file.OpenReadStream();
            return await UploadPhotoAsync(
                stream,
                file.FileName,
                file.ContentType,
                cancellationToken);
        }
        catch (Exception ex)
        {
            return Result<PhotoUploadResponseModel>.SystemError(ex.Message);
        }
    }

    public async Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
        Stream stream,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!stream.CanRead)
            {
                return Result<PhotoUploadResponseModel>.ValidationError("The image stream cannot be read.");
            }

            if (!AllowedContentTypes.Contains(contentType))
            {
                return Result<PhotoUploadResponseModel>.ValidationError(
                    "Only JPEG, PNG, and WebP images are supported.");
            }

            var uploadParams = new ImageUploadParams
            {
                File = new FileDescription(fileName, stream),
                UseFilename = true,
                UniqueFilename = true,
                Overwrite = false
            };

            var uploadResult = await _cloudinary.UploadAsync(uploadParams, cancellationToken);

            if (uploadResult.Error is not null)
            {
                return Result<PhotoUploadResponseModel>.Failure(uploadResult.Error.Message);
            }

            var imageUrl = uploadResult.SecureUrl?.ToString();
            if (string.IsNullOrWhiteSpace(imageUrl) || string.IsNullOrWhiteSpace(uploadResult.PublicId))
            {
                return Result<PhotoUploadResponseModel>.Failure(
                    "Cloudinary did not return the uploaded image details.");
            }

            return Result<PhotoUploadResponseModel>.Success(
                new PhotoUploadResponseModel
                {
                    ImageUrl = imageUrl,
                    PublicId = uploadResult.PublicId
                },
                "Photo uploaded successfully.");
        }
        catch (Exception ex)
        {
            return Result<PhotoUploadResponseModel>.SystemError(ex.Message);
        }
    }

    public async Task<Result<string>> DeletePhotoAsync(
        string publicId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _cloudinary.DestroyAsync(new DeletionParams(publicId)
            {
                ResourceType = ResourceType.Image,
                Invalidate = true
            });

            return string.Equals(result.Result, "ok", StringComparison.OrdinalIgnoreCase)
                || string.Equals(result.Result, "not found", StringComparison.OrdinalIgnoreCase)
                ? Result<string>.Success(result.Result)
                : Result<string>.Failure(result.Error?.Message ?? "Cloudinary image deletion failed.");
        }
        catch (Exception ex)
        {
            return Result<string>.SystemError(ex.Message);
        }
    }
}
