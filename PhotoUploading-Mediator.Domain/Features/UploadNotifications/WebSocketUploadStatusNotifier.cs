using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

public sealed class PhotoUploadHub(
    AppDbContext dbContext,
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor) : Hub
{
    public static string GetGroupName(Guid operationId) => $"upload-op:{operationId:N}";

    public async Task SubscribeToOperation(Guid operationId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GetGroupName(operationId));

        var product = await dbContext.TblProducts
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.ImageUploadOperationId == operationId, Context.ConnectionAborted);

        if (product is null || !SseUploadChannelManager.IsTerminalStatus(product.ImageUploadStatus))
        {
            return;
        }

        var methodName = optionsMonitor.CurrentValue.WebSocket.ClientMethodName;
        var snapshot = new UploadStatusNotification(
            product.ProductId,
            operationId,
            product.ImageUploadStatus,
            product.ImageUrl,
            product.ImagePublicId,
            product.ImageUploadStatus == ImageUploadStatus.Failed ? "Photo upload failed." : null,
            product.UpdatedAt ?? product.CreatedAt);

        await Clients.Caller.SendAsync(methodName, snapshot, Context.ConnectionAborted);
    }

    public Task UnsubscribeFromOperation(Guid operationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GetGroupName(operationId));
}

public sealed class WebSocketUploadStatusNotifier(
    IHubContext<PhotoUploadHub> hubContext,
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor) : IUploadStatusNotifier
{
    public UploadNotificationProvider Provider => UploadNotificationProvider.WebSocket;

    public Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default)
    {
        var methodName = optionsMonitor.CurrentValue.WebSocket.ClientMethodName;
        var groupName = PhotoUploadHub.GetGroupName(notification.OperationId);
        return hubContext.Clients.Group(groupName).SendAsync(methodName, notification, cancellationToken);
    }
}
