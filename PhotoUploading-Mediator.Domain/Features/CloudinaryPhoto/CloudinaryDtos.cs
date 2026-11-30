using System;
using System.Collections.Generic;
using System.Text;

namespace PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;

public interface ICloudinaryService
{
    Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
        Microsoft.AspNetCore.Http.IFormFile file,
        CancellationToken cancellationToken = default);

    Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
        Stream stream,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default);

    Task<Result<string>> DeletePhotoAsync(
        string publicId,
        CancellationToken cancellationToken = default);
}

public class CloudinarySetting
{
    public string CloudName { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;

    public string ApiSecret { get; set; } = string.Empty;
}

public class PhotoUploadResponseModel
{
    public string ImageUrl { get; set; } = string.Empty;

    public string PublicId { get; set; } = string.Empty;
}
