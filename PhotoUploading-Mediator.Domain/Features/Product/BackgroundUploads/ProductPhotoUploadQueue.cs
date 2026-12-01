using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public sealed record ProductPhotoUploadJob(
    int ProductId,
    Guid OperationId,
    string StagingId,
    string FileName,
    string ContentType);

public interface IProductPhotoUploadQueue
{
    ValueTask EnqueueAsync(ProductPhotoUploadJob job, CancellationToken cancellationToken);
    ValueTask<ProductPhotoUploadJob> DequeueAsync(CancellationToken cancellationToken);
}

public sealed class ProductPhotoUploadQueue : IProductPhotoUploadQueue
{
    private readonly Channel<ProductPhotoUploadJob> _channel;
    private readonly TimeSpan _enqueueTimeout;
    private readonly HashSet<Guid> _queuedOperations = [];
    private readonly Lock _syncRoot = new();

    public ProductPhotoUploadQueue(IOptions<BackgroundPhotoUploadOptions> options)
    {
        var settings = options.Value;
        _enqueueTimeout = TimeSpan.FromSeconds(settings.EnqueueTimeoutSeconds);
        _channel = Channel.CreateBounded<ProductPhotoUploadJob>(new BoundedChannelOptions(settings.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    }

    public async ValueTask EnqueueAsync(
        ProductPhotoUploadJob job,
        CancellationToken cancellationToken)
    {
        lock (_syncRoot)
        {
            if (!_queuedOperations.Add(job.OperationId))
            {
                return;
            }
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_enqueueTimeout);
        try
        {
            await _channel.Writer.WriteAsync(job, timeout.Token);
        }
        catch
        {
            lock (_syncRoot)
            {
                _queuedOperations.Remove(job.OperationId);
            }

            throw;
        }
    }

    public async ValueTask<ProductPhotoUploadJob> DequeueAsync(CancellationToken cancellationToken)
    {
        var job = await _channel.Reader.ReadAsync(cancellationToken);
        lock (_syncRoot)
        {
            _queuedOperations.Remove(job.OperationId);
        }

        return job;
    }
}
