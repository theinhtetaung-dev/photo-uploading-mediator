using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain;
using PhotoUploading_Mediator.Domain.Features.Product;
using PhotoUploading_Mediator.Domain.Features.UploadNotifications;
using Xunit;

namespace PhotoUploading_Mediator.Tests;

public sealed class UploadNotificationTests
{
    [Fact]
    public async Task DynamicNotifier_SwitchesBetweenAllThreeKeyedStrategies_ViaOptionsMonitor()
    {
        var optionsMonitor = new MutableOptionsMonitor<UploadNotificationOptions>(new UploadNotificationOptions
        {
            Provider = UploadNotificationProvider.Push
        });

        var dispatcher = new RecordingPushDispatcher();
        var hubProxy = new RecordingClientProxy();
        var hubContext = new FakeHubContext(hubProxy);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IOptionsMonitor<UploadNotificationOptions>>(optionsMonitor);
        services.AddUploadNotifications();
        services.AddSingleton<IPushNotificationDispatcher>(dispatcher);
        services.AddSingleton<IHubContext<PhotoUploadHub>>(hubContext);

        await using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<IPushSubscriptionStore>();
        var sseManager = provider.GetRequiredService<ISseUploadChannelManager>();

        var op1 = Guid.NewGuid();
        store.Register(op1, "fcm-token-1", "android");
        await using (var scope = provider.CreateAsyncScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<IUploadStatusNotifier>();
            Assert.Equal(UploadNotificationProvider.Push, notifier.Provider);
            await notifier.NotifyAsync(CreateNotification(1, op1, ImageUploadStatus.Completed));
        }

        Assert.Single(dispatcher.Dispatched);
        Assert.Empty(hubProxy.SentMessages);

        optionsMonitor.Update(new UploadNotificationOptions { Provider = UploadNotificationProvider.SSE });
        var op2 = Guid.NewGuid();
        await using var sseSub = sseManager.Subscribe(op2);
        await using (var scope = provider.CreateAsyncScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<IUploadStatusNotifier>();
            Assert.Equal(UploadNotificationProvider.SSE, notifier.Provider);
            await notifier.NotifyAsync(CreateNotification(2, op2, ImageUploadStatus.Completed));
        }

        var sseReceived = await sseSub.Reader.ReadAsync();
        Assert.Equal(op2, sseReceived.OperationId);
        Assert.Single(dispatcher.Dispatched);

        optionsMonitor.Update(new UploadNotificationOptions { Provider = UploadNotificationProvider.WebSocket });
        var op3 = Guid.NewGuid();
        await using (var scope = provider.CreateAsyncScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<IUploadStatusNotifier>();
            Assert.Equal(UploadNotificationProvider.WebSocket, notifier.Provider);
            await notifier.NotifyAsync(CreateNotification(3, op3, ImageUploadStatus.Completed));
        }

        var sent = Assert.Single(hubProxy.SentMessages);
        Assert.Equal("UploadStatusChanged", sent.Method);
        Assert.Equal(PhotoUploadHub.GetGroupName(op3), hubContext.LastGroupName);
    }

    [Fact]
    public void Descriptor_ReturnsEndpointMetadataMatchingActiveProvider()
    {
        var monitor = new MutableOptionsMonitor<UploadNotificationOptions>(new UploadNotificationOptions
        {
            Provider = UploadNotificationProvider.SSE
        });
        var descriptor = new UploadNotificationDescriptor(monitor);
        var operationId = Guid.NewGuid();

        var sseInfo = descriptor.Describe(operationId);
        Assert.Equal(UploadNotificationProvider.SSE, sseInfo.Strategy);
        Assert.Equal($"/api/upload-notifications/sse/{operationId}", sseInfo.StreamUrl);
        Assert.Null(sseInfo.HubUrl);
        Assert.Null(sseInfo.PushSubscriptionUrl);

        monitor.Update(new UploadNotificationOptions { Provider = UploadNotificationProvider.WebSocket });
        var wsInfo = descriptor.Describe(operationId);
        Assert.Equal(UploadNotificationProvider.WebSocket, wsInfo.Strategy);
        Assert.Equal("/hubs/photo-upload", wsInfo.HubUrl);
        Assert.Equal("UploadStatusChanged", wsInfo.HubEventName);
        Assert.Null(wsInfo.StreamUrl);

        monitor.Update(new UploadNotificationOptions { Provider = UploadNotificationProvider.Push });
        var pushInfo = descriptor.Describe(operationId);
        Assert.Equal(UploadNotificationProvider.Push, pushInfo.Strategy);
        Assert.Equal("/api/upload-notifications/push/subscriptions", pushInfo.PushSubscriptionUrl);
        Assert.Null(pushInfo.StreamUrl);
        Assert.Null(pushInfo.HubUrl);
    }

    [Fact]
    public async Task PushNotifier_SkipsNonTerminalAndConsumesTokensOnTerminalStatus()
    {
        var monitor = new MutableOptionsMonitor<UploadNotificationOptions>(new UploadNotificationOptions());
        var store = new InMemoryPushSubscriptionStore(monitor);
        var dispatcher = new RecordingPushDispatcher();
        var notifier = new PushUploadStatusNotifier(store, dispatcher, NullLogger<PushUploadStatusNotifier>.Instance);
        var operationId = Guid.NewGuid();

        store.Register(operationId, "token-abc", "ios");

        await notifier.NotifyAsync(CreateNotification(10, operationId, ImageUploadStatus.Processing));
        Assert.Empty(dispatcher.Dispatched);
        Assert.Single(store.Get(operationId));

        await notifier.NotifyAsync(CreateNotification(10, operationId, ImageUploadStatus.Completed));
        Assert.Single(dispatcher.Dispatched);
        Assert.Empty(store.Get(operationId));
    }

    [Fact]
    public async Task SseChannelManager_ReplaysTerminalNotificationForLateSubscribers()
    {
        var monitor = new MutableOptionsMonitor<UploadNotificationOptions>(new UploadNotificationOptions());
        var manager = new SseUploadChannelManager(monitor);
        var operationId = Guid.NewGuid();

        await manager.PublishAsync(CreateNotification(5, operationId, ImageUploadStatus.Completed));

        await using var lateSubscription = manager.Subscribe(operationId);
        var received = await lateSubscription.Reader.ReadAsync();

        Assert.Equal(ImageUploadStatus.Completed, received.Status);
        Assert.Equal(operationId, received.OperationId);
        Assert.False(await lateSubscription.Reader.WaitToReadAsync());
    }

    [Fact]
    public async Task UploadedHandler_NotifiesAfterPersistence_AndSwallowsNotifierFailure()
    {
        await using var dbContext = CreateDbContext();
        var operationId = Guid.NewGuid();
        dbContext.TblProducts.Add(new TblProduct
        {
            ProductId = 1,
            ProductName = "Camera",
            Price = 100,
            StockQuantity = 2,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            ImageUploadStatus = ImageUploadStatus.Processing,
            ImageUploadOperationId = operationId,
            ImageStagingId = "staging-1",
            ImageFileName = "photo.png",
            ImageContentType = "image/png"
        });
        await dbContext.SaveChangesAsync();

        var handler = new ProductPhotoUploadedHandler(
            dbContext,
            NullLogger<ProductPhotoUploadedHandler>.Instance,
            new ThrowingUploadStatusNotifier());

        await handler.Handle(
            new ProductPhotoUploaded(1, operationId, "products/one", "https://example.test/one.jpg"),
            CancellationToken.None);

        var product = await dbContext.TblProducts.SingleAsync();
        Assert.Equal(ImageUploadStatus.Completed, product.ImageUploadStatus);
        Assert.Equal("https://example.test/one.jpg", product.ImageUrl);
    }

    [Fact]
    public async Task FailedHandler_NotifiesWithFailureReason()
    {
        await using var dbContext = CreateDbContext();
        var operationId = Guid.NewGuid();
        dbContext.TblProducts.Add(new TblProduct
        {
            ProductId = 2,
            ProductName = "Lens",
            Price = 200,
            StockQuantity = 1,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            ImageUploadStatus = ImageUploadStatus.Processing,
            ImageUploadOperationId = operationId,
            ImageStagingId = "staging-2",
            ImageFileName = "lens.png",
            ImageContentType = "image/png"
        });
        await dbContext.SaveChangesAsync();

        var recordingNotifier = new RecordingUploadStatusNotifier(UploadNotificationProvider.SSE);
        var handler = new ProductPhotoUploadFailedHandler(
            dbContext,
            NullLogger<ProductPhotoUploadFailedHandler>.Instance,
            recordingNotifier);

        await handler.Handle(
            new ProductPhotoUploadFailed(2, operationId, "Cloudinary timeout"),
            CancellationToken.None);

        var notification = Assert.Single(recordingNotifier.Notifications);
        Assert.Equal(ImageUploadStatus.Failed, notification.Status);
        Assert.Equal("Cloudinary timeout", notification.ErrorMessage);
    }

    private static UploadStatusNotification CreateNotification(
        int productId,
        Guid operationId,
        ImageUploadStatus status) =>
        new(
            productId,
            operationId,
            status,
            status == ImageUploadStatus.Completed ? "https://example.test/photo.jpg" : null,
            status == ImageUploadStatus.Completed ? "products/photo" : null,
            status == ImageUploadStatus.Failed ? "Upload error" : null,
            DateTime.UtcNow);

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private sealed class MutableOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        private event Action<T, string?>? Changed;

        public T CurrentValue { get; private set; } = currentValue;

        public T Get(string? name) => CurrentValue;

        public IDisposable OnChange(Action<T, string?> listener)
        {
            Changed += listener;
            return new Subscription(() => Changed -= listener);
        }

        public void Update(T nextValue)
        {
            CurrentValue = nextValue;
            Changed?.Invoke(nextValue, Options.DefaultName);
        }

        private sealed class Subscription(Action dispose) : IDisposable
        {
            public void Dispose() => dispose();
        }
    }

    private sealed class RecordingPushDispatcher : IPushNotificationDispatcher
    {
        public List<(IReadOnlyList<PushSubscriptionEntry> Subscriptions, UploadStatusNotification Notification)> Dispatched { get; } = [];

        public Task SendAsync(
            IReadOnlyList<PushSubscriptionEntry> subscriptions,
            UploadStatusNotification notification,
            CancellationToken cancellationToken = default)
        {
            Dispatched.Add((subscriptions, notification));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingUploadStatusNotifier(UploadNotificationProvider provider) : IUploadStatusNotifier
    {
        public UploadNotificationProvider Provider { get; } = provider;

        public List<UploadStatusNotification> Notifications { get; } = [];

        public Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default)
        {
            Notifications.Add(notification);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingUploadStatusNotifier : IUploadStatusNotifier
    {
        public UploadNotificationProvider Provider => UploadNotificationProvider.Push;

        public Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated notification channel failure.");
    }

    private sealed class RecordingClientProxy : IClientProxy
    {
        public List<(string Method, object?[] Args)> SentMessages { get; } = [];

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            SentMessages.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHubContext(RecordingClientProxy groupProxy) : IHubContext<PhotoUploadHub>
    {
        public string? LastGroupName { get; private set; }

        public IHubClients Clients => new FakeHubClients(this, groupProxy);

        public IGroupManager Groups => throw new NotSupportedException();

        private sealed class FakeHubClients(FakeHubContext parent, RecordingClientProxy groupProxy) : IHubClients
        {
            public IClientProxy All => throw new NotSupportedException();
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
            public IClientProxy Client(string connectionId) => throw new NotSupportedException();
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
            public IClientProxy User(string userId) => throw new NotSupportedException();
            public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();

            public IClientProxy Group(string groupName)
            {
                parent.LastGroupName = groupName;
                return groupProxy;
            }
        }
    }
}
