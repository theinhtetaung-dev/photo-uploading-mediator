using MediatR;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public sealed record ProductPhotoUploadRequested(
    int ProductId,
    Guid OperationId,
    string StagingId,
    string FileName,
    string ContentType) : INotification;

public sealed record ProductPhotoUploaded(
    int ProductId,
    Guid OperationId,
    string PublicId,
    string SecureUrl) : INotification;

public sealed record ProductPhotoUploadFailed(
    int ProductId,
    Guid OperationId,
    string Reason) : INotification;

public sealed class StaleProductPhotoUploadException : Exception
{
    public StaleProductPhotoUploadException(string message)
        : base(message)
    {
    }
}
