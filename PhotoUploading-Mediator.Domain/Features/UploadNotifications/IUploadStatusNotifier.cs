namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

public interface IUploadStatusNotifier
{
    UploadNotificationProvider Provider { get; }

    Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default);
}

public interface IUploadNotificationDescriptor
{
    UploadNotificationInfo Describe(Guid operationId);

    ActiveNotificationStrategyResponse GetActiveStrategyInfo();
}
