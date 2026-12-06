using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

public interface ISseUploadChannelManager
{
    SseSubscription Subscribe(Guid operationId);

    Task PublishAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default);
}

public sealed class SseSubscription : IAsyncDisposable
{
    private readonly Action _unsubscribe;

    internal SseSubscription(ChannelReader<UploadStatusNotification> reader, Action unsubscribe)
    {
        Reader = reader;
        _unsubscribe = unsubscribe;
    }

    public ChannelReader<UploadStatusNotification> Reader { get; }

    public ValueTask DisposeAsync()
    {
        _unsubscribe();
        return ValueTask.CompletedTask;
    }
}

public sealed class SseUploadChannelManager(
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor) : ISseUploadChannelManager
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Channel<UploadStatusNotification>>> _subscribers = new();
    private readonly ConcurrentDictionary<Guid, UploadStatusNotification> _terminalCache = new();
    private readonly ConcurrentQueue<Guid> _terminalCacheOrder = new();

    public SseSubscription Subscribe(Guid operationId)
    {
        var capacity = Math.Max(1, optionsMonitor.CurrentValue.Sse.ChannelCapacity);
        var channel = Channel.CreateBounded<UploadStatusNotification>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var subscriptionId = Guid.NewGuid();
        var operationSubscribers = _subscribers.GetOrAdd(
            operationId,
            _ => new ConcurrentDictionary<Guid, Channel<UploadStatusNotification>>());
        operationSubscribers[subscriptionId] = channel;

        // Check after registering so a concurrent publish cannot slip between check and subscribe.
        if (_terminalCache.TryGetValue(operationId, out var terminal))
        {
            channel.Writer.TryWrite(terminal);
            channel.Writer.TryComplete();
        }

        return new SseSubscription(channel.Reader, () => RemoveSubscriber(operationId, subscriptionId, channel));
    }

    public async Task PublishAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default)
    {
        var isTerminal = IsTerminalStatus(notification.Status);
        if (isTerminal)
        {
            CacheTerminalNotification(notification);
        }

        if (!_subscribers.TryGetValue(notification.OperationId, out var operationSubscribers))
        {
            return;
        }

        foreach (var subscriber in operationSubscribers.Values)
        {
            await subscriber.Writer.WriteAsync(notification, cancellationToken);
            if (isTerminal)
            {
                subscriber.Writer.TryComplete();
            }
        }
    }

    private void CacheTerminalNotification(UploadStatusNotification notification)
    {
        var isNew = _terminalCache.TryAdd(notification.OperationId, notification);
        if (!isNew)
        {
            _terminalCache[notification.OperationId] = notification;
            return;
        }

        _terminalCacheOrder.Enqueue(notification.OperationId);
        var limit = Math.Max(1, optionsMonitor.CurrentValue.Sse.MaxCachedTerminalResults);
        while (_terminalCache.Count > limit && _terminalCacheOrder.TryDequeue(out var oldest))
        {
            _terminalCache.TryRemove(oldest, out _);
        }
    }

    private void RemoveSubscriber(
        Guid operationId,
        Guid subscriptionId,
        Channel<UploadStatusNotification> channel)
    {
        channel.Writer.TryComplete();
        if (_subscribers.TryGetValue(operationId, out var operationSubscribers))
        {
            operationSubscribers.TryRemove(subscriptionId, out _);
            if (operationSubscribers.IsEmpty)
            {
                _subscribers.TryRemove(operationId, out _);
            }
        }
    }

    internal static bool IsTerminalStatus(ImageUploadStatus status) =>
        status is ImageUploadStatus.Completed or ImageUploadStatus.Failed;
}

public sealed class SseUploadStatusNotifier(
    ISseUploadChannelManager channelManager) : IUploadStatusNotifier
{
    public UploadNotificationProvider Provider => UploadNotificationProvider.SSE;

    public Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default) =>
        channelManager.PublishAsync(notification, cancellationToken);
}
