using System.ComponentModel.DataAnnotations;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public sealed class BackgroundPhotoUploadOptions
{
    public const string SectionName = "BackgroundPhotoUpload";

    [Range(1, 10_000)]
    public int QueueCapacity { get; set; } = 100;

    [Required]
    public string StagingDirectory { get; set; } = "App_Data/photo-staging";

    [Range(1, 100 * 1024 * 1024)]
    public long MaxFileSizeInBytes { get; set; } = 10 * 1024 * 1024;

    [Range(1, long.MaxValue)]
    public long MaxStagingStorageBytes { get; set; } = 1024L * 1024 * 1024;

    [Range(1, 60)]
    public int EnqueueTimeoutSeconds { get; set; } = 5;

    [Range(1, 10)]
    public int MaxRetryAttempts { get; set; } = 3;

    [Range(1, 300)]
    public int RetryDelaySeconds { get; set; } = 2;

    [Range(1, 720)]
    public int StagingFileRetentionHours { get; set; } = 24;
}
