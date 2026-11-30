using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public sealed record StagedPhoto(
    string StagingId,
    string FileName,
    string ContentType,
    long Length);

public interface IImageStagingService
{
    Task<Result<StagedPhoto>> StageAsync(IFormFile file, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string stagingId, CancellationToken cancellationToken);
    Task DeleteAsync(string stagingId, CancellationToken cancellationToken);
    Task CleanupExpiredAsync(IReadOnlySet<string> protectedStagingIds, CancellationToken cancellationToken);
}

public sealed class ImageStagingService : IImageStagingService
{
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    private readonly string _stagingDirectory;
    private readonly BackgroundPhotoUploadOptions _options;
    private readonly ILogger<ImageStagingService> _logger;
    private readonly SemaphoreSlim _storageLock = new(1, 1);

    public ImageStagingService(
        IWebHostEnvironment environment,
        IOptions<BackgroundPhotoUploadOptions> options,
        ILogger<ImageStagingService> logger)
    {
        _options = options.Value;
        _logger = logger;
        _stagingDirectory = Path.IsPathRooted(_options.StagingDirectory)
            ? Path.GetFullPath(_options.StagingDirectory)
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, _options.StagingDirectory));

        Directory.CreateDirectory(_stagingDirectory);
    }

    public async Task<Result<StagedPhoto>> StageAsync(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return Result<StagedPhoto>.ValidationError("Please select an image to upload.");
        }

        if (file.Length > _options.MaxFileSizeInBytes)
        {
            return Result<StagedPhoto>.ValidationError(
                $"The image size must not exceed {_options.MaxFileSizeInBytes} bytes.");
        }

        if (!AllowedContentTypes.Contains(file.ContentType))
        {
            return Result<StagedPhoto>.ValidationError("Only JPEG, PNG, and WebP images are supported.");
        }

        await using var source = file.OpenReadStream();
        if (!await HasValidSignatureAsync(source, file.ContentType, cancellationToken))
        {
            return Result<StagedPhoto>.ValidationError("The uploaded file content is not a valid supported image.");
        }

        source.Position = 0;
        await _storageLock.WaitAsync(cancellationToken);
        try
        {
            var usedBytes = Directory.EnumerateFiles(_stagingDirectory, "*.upload")
                .Sum(path => new FileInfo(path).Length);
            if (usedBytes + file.Length > _options.MaxStagingStorageBytes)
            {
                return Result<StagedPhoto>.Failure("Temporary image storage is full. Please try again later.");
            }

            var stagingId = Guid.NewGuid().ToString("N");
            var path = GetSafePath(stagingId);
            await using var destination = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await source.CopyToAsync(destination, cancellationToken);

            _logger.LogInformation("Staged product photo {StagingId} with {Length} bytes", stagingId, file.Length);
            return Result<StagedPhoto>.Success(new StagedPhoto(
                stagingId,
                Path.GetFileName(file.FileName),
                file.ContentType,
                file.Length));
        }
        finally
        {
            _storageLock.Release();
        }
    }

    public Task<Stream> OpenReadAsync(string stagingId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = new FileStream(
            GetSafePath(stagingId),
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string stagingId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetSafePath(stagingId);
        if (File.Exists(path))
        {
            File.Delete(path);
            _logger.LogInformation("Deleted staged product photo {StagingId}", stagingId);
        }

        return Task.CompletedTask;
    }

    public Task CleanupExpiredAsync(
        IReadOnlySet<string> protectedStagingIds,
        CancellationToken cancellationToken)
    {
        var cutoff = DateTime.UtcNow.AddHours(-_options.StagingFileRetentionHours);
        foreach (var path in Directory.EnumerateFiles(_stagingDirectory, "*.upload"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stagingId = Path.GetFileNameWithoutExtension(path);
            if (!protectedStagingIds.Contains(stagingId) && File.GetLastWriteTimeUtc(path) < cutoff)
            {
                File.Delete(path);
                _logger.LogInformation("Deleted abandoned staged photo {StagingId}", stagingId);
            }
        }

        return Task.CompletedTask;
    }

    private string GetSafePath(string stagingId)
    {
        if (!Guid.TryParseExact(stagingId, "N", out _))
        {
            throw new ArgumentException("Invalid staging identifier.", nameof(stagingId));
        }

        return Path.Combine(_stagingDirectory, $"{stagingId}.upload");
    }

    private static async Task<bool> HasValidSignatureAsync(
        Stream stream,
        string contentType,
        CancellationToken cancellationToken)
    {
        var header = new byte[12];
        var read = await stream.ReadAsync(header, cancellationToken);
        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            "image/png" => read >= 8 && header.AsSpan(0, 8).SequenceEqual(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "image/webp" => read >= 12
                && header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                && header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }
}
