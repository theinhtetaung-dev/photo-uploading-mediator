using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

/// <summary>
/// Routes status notifications to whichever keyed <see cref="IUploadStatusNotifier"/>
/// strategy is currently configured in <see cref="UploadNotificationOptions"/>.
/// </summary>
public sealed class DynamicUploadStatusNotifier(
    IServiceProvider serviceProvider,
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor)
    : IUploadStatusNotifier
{
    public UploadNotificationProvider Provider => optionsMonitor.CurrentValue.Provider;

    public Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default)
    {
        var activeProvider = Provider;
        var strategy = serviceProvider.GetRequiredKeyedService<IUploadStatusNotifier>(activeProvider);
        return strategy.NotifyAsync(notification, cancellationToken);
    }
}

public sealed class UploadNotificationDescriptor(
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor)
    : IUploadNotificationDescriptor
{
    private const string PushSubscriptionEndpoint = "/api/upload-notifications/push/subscriptions";

    public UploadNotificationInfo Describe(Guid operationId)
    {
        var options = optionsMonitor.CurrentValue;
        var ssePrefix = options.Sse.StreamRoutePrefix.TrimEnd('/');

        return options.Provider switch
        {
            UploadNotificationProvider.Push => new UploadNotificationInfo(
                UploadNotificationProvider.Push,
                operationId,
                StreamUrl: null,
                HubUrl: null,
                HubEventName: null,
                PushSubscriptionUrl: PushSubscriptionEndpoint),
            UploadNotificationProvider.SSE => new UploadNotificationInfo(
                UploadNotificationProvider.SSE,
                operationId,
                StreamUrl: $"{ssePrefix}/{operationId}",
                HubUrl: null,
                HubEventName: null,
                PushSubscriptionUrl: null),
            UploadNotificationProvider.WebSocket => new UploadNotificationInfo(
                UploadNotificationProvider.WebSocket,
                operationId,
                StreamUrl: null,
                HubUrl: options.WebSocket.HubPath,
                HubEventName: options.WebSocket.ClientMethodName,
                PushSubscriptionUrl: null),
            _ => throw new InvalidOperationException($"Unsupported upload notification provider: {options.Provider}")
        };
    }

    public ActiveNotificationStrategyResponse GetActiveStrategyInfo()
    {
        var options = optionsMonitor.CurrentValue;
        var ssePrefix = options.Sse.StreamRoutePrefix.TrimEnd('/');

        return options.Provider switch
        {
            UploadNotificationProvider.Push => new ActiveNotificationStrategyResponse(
                UploadNotificationProvider.Push,
                StreamUrlTemplate: null,
                HubUrl: null,
                HubEventName: null,
                PushSubscriptionUrl: PushSubscriptionEndpoint),
            UploadNotificationProvider.SSE => new ActiveNotificationStrategyResponse(
                UploadNotificationProvider.SSE,
                StreamUrlTemplate: $"{ssePrefix}/{{operationId}}",
                HubUrl: null,
                HubEventName: null,
                PushSubscriptionUrl: null),
            UploadNotificationProvider.WebSocket => new ActiveNotificationStrategyResponse(
                UploadNotificationProvider.WebSocket,
                StreamUrlTemplate: null,
                HubUrl: options.WebSocket.HubPath,
                HubEventName: options.WebSocket.ClientMethodName,
                PushSubscriptionUrl: null),
            _ => throw new InvalidOperationException($"Unsupported upload notification provider: {options.Provider}")
        };
    }
}
