using System.ComponentModel.DataAnnotations;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

public sealed class UploadNotificationOptions
{
    public const string SectionName = "UploadNotification";

    [EnumDataType(typeof(UploadNotificationProvider))]
    public UploadNotificationProvider Provider { get; set; } = UploadNotificationProvider.SSE;

    public PushNotificationOptions Push { get; set; } = new();

    public SseNotificationOptions Sse { get; set; } = new();

    public WebSocketNotificationOptions WebSocket { get; set; } = new();
}

public sealed class PushNotificationOptions
{
    public bool UseSimulatedFallback { get; set; } = true;

    public string? ServiceAccountJsonPath { get; set; }

    public string? ProjectId { get; set; }

    [Range(1, 300)]
    public int RequestTimeoutSeconds { get; set; } = 15;

    [Range(1, 100_000)]
    public int MaxPendingSubscriptions { get; set; } = 10_000;
}

public sealed class SseNotificationOptions
{
    [Required]
    public string StreamRoutePrefix { get; set; } = "/api/upload-notifications/sse";

    [Range(5, 120)]
    public int HeartbeatIntervalSeconds { get; set; } = 15;

    [Range(1, 128)]
    public int ChannelCapacity { get; set; } = 16;

    [Range(1, 50_000)]
    public int MaxCachedTerminalResults { get; set; } = 2_000;
}

public sealed class WebSocketNotificationOptions
{
    [Required]
    public string HubPath { get; set; } = "/hubs/photo-upload";

    [Required]
    public string ClientMethodName { get; set; } = "UploadStatusChanged";
}
