using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

[Route("api/upload-notifications")]
[ApiController]
public class UploadNotificationsController(
    AppDbContext dbContext,
    IPushSubscriptionStore pushSubscriptionStore,
    ISseUploadChannelManager sseChannelManager,
    IUploadNotificationDescriptor descriptor,
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor) : ControllerBase
{
    private static readonly JsonSerializerOptions SseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [HttpGet("strategy")]
    public ActionResult<Result<ActiveNotificationStrategyResponse>> GetActiveStrategy() =>
        Ok(Result<ActiveNotificationStrategyResponse>.Success(descriptor.GetActiveStrategyInfo()));

    [HttpPost("push/subscriptions")]
    public async Task<IActionResult> RegisterPushSubscription(
        [FromBody] PushSubscriptionRequest request,
        CancellationToken cancellationToken)
    {
        var exists = await dbContext.TblProducts
            .AsNoTracking()
            .AnyAsync(item => item.ImageUploadOperationId == request.OperationId, cancellationToken);

        if (!exists)
        {
            return NotFound(Result<PushSubscriptionResponse>.NotFound("Upload operation not found."));
        }

        var entry = pushSubscriptionStore.Register(request.OperationId, request.DeviceToken, request.Platform);
        var response = new PushSubscriptionResponse(
            entry.OperationId,
            entry.DeviceToken,
            entry.Platform,
            entry.RegisteredAtUtc);

        return Ok(Result<PushSubscriptionResponse>.Success(response, "Push subscription registered."));
    }

    [HttpGet("sse/{operationId:guid}")]
    public async Task StreamUploadStatus(Guid operationId, CancellationToken cancellationToken)
    {
        var product = await dbContext.TblProducts
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.ImageUploadOperationId == operationId, cancellationToken);

        if (product is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            await Response.WriteAsJsonAsync(
                Result<string>.NotFound("Upload operation not found."),
                cancellationToken);
            return;
        }

        Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        var currentSnapshot = new UploadStatusNotification(
            product.ProductId,
            operationId,
            product.ImageUploadStatus,
            product.ImageUrl,
            product.ImagePublicId,
            product.ImageUploadStatus == ImageUploadStatus.Failed ? "Photo upload failed." : null,
            product.UpdatedAt ?? product.CreatedAt);

        if (SseUploadChannelManager.IsTerminalStatus(currentSnapshot.Status))
        {
            await WriteSseEventAsync(currentSnapshot, cancellationToken);
            return;
        }

        await using var subscription = sseChannelManager.Subscribe(operationId);
        await WriteSseEventAsync(currentSnapshot, cancellationToken);

        var heartbeatDelay = TimeSpan.FromSeconds(
            Math.Max(5, optionsMonitor.CurrentValue.Sse.HeartbeatIntervalSeconds));

        while (!cancellationToken.IsCancellationRequested)
        {
            var readTask = subscription.Reader.WaitToReadAsync(cancellationToken).AsTask();
            var heartbeatTask = Task.Delay(heartbeatDelay, cancellationToken);
            var completed = await Task.WhenAny(readTask, heartbeatTask);

            if (completed == heartbeatTask)
            {
                await Response.WriteAsync(": heartbeat\n\n", cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
                continue;
            }

            if (!await readTask)
            {
                break;
            }

            while (subscription.Reader.TryRead(out var update))
            {
                await WriteSseEventAsync(update, cancellationToken);
                if (SseUploadChannelManager.IsTerminalStatus(update.Status))
                {
                    return;
                }
            }
        }
    }

    private async Task WriteSseEventAsync(
        UploadStatusNotification notification,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(notification, SseJsonOptions);
        await Response.WriteAsync($"event: upload-status\ndata: {json}\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    }
}
