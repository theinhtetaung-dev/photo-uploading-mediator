using System.ComponentModel.DataAnnotations;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

public enum UploadNotificationProvider
{
    Push,
    SSE,
    WebSocket
}

public sealed record UploadStatusNotification(
    int ProductId,
    Guid OperationId,
    ImageUploadStatus Status,
    string? ImageUrl,
    string? ImagePublicId,
    string? ErrorMessage,
    DateTime OccurredAtUtc);

public sealed record UploadNotificationInfo(
    UploadNotificationProvider Strategy,
    Guid OperationId,
    string? StreamUrl,
    string? HubUrl,
    string? HubEventName,
    string? PushSubscriptionUrl);

public sealed record ActiveNotificationStrategyResponse(
    UploadNotificationProvider ActiveStrategy,
    string? StreamUrlTemplate,
    string? HubUrl,
    string? HubEventName,
    string? PushSubscriptionUrl);

public sealed record PushSubscriptionRequest(
    [Required] Guid OperationId,
    [Required, StringLength(512)] string DeviceToken,
    [StringLength(50)] string? Platform = null);

public sealed record PushSubscriptionResponse(
    Guid OperationId,
    string DeviceToken,
    string Platform,
    DateTime RegisteredAtUtc);
