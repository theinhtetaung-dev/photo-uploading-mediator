using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace PhotoUploading_Mediator.DataAccess.AppDbContextModels;

[Table("TBL_PRODUCT")]
public partial class TblProduct
{
    [Key]
    [Column("ProductID")]
    public int ProductId { get; set; }

    [StringLength(150)]
    public string ProductName { get; set; } = null!;

    public string? Description { get; set; }

    [Column(TypeName = "decimal(18, 2)")]
    public decimal Price { get; set; }

    public int StockQuantity { get; set; }

    [StringLength(1000)]
    public string? ImageUrl { get; set; }

    [Column("ImagePublicID")]
    [StringLength(255)]
    public string? ImagePublicId { get; set; }

    public ImageUploadStatus ImageUploadStatus { get; set; }

    public Guid? ImageUploadOperationId { get; set; }

    [StringLength(255)]
    public string? ImageStagingId { get; set; }

    [StringLength(255)]
    public string? ImageFileName { get; set; }

    [StringLength(100)]
    public string? ImageContentType { get; set; }

    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

public enum ImageUploadStatus
{
    None,
    Pending,
    Processing,
    Completed,
    Failed
}
