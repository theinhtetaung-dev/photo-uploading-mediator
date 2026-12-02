namespace PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;

public interface ICloudinaryService
{
    Task<Result<PhotoUploadResponseModel>> UploadPhotoAsync(
        Stream stream,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default);

    Task<Result<string>> DeletePhotoAsync(
        string publicId,
        CancellationToken cancellationToken = default);
}
