using System;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain.Features.UploadNotifications;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public class ProductCreateReqModel
{
    [Required]
    [StringLength(150)]
    public string ProductName { get; set; } = null!;
    public string? Description { get; set; }
    [Required]
    public decimal Price { get; set; }
    [Required]
    public int StockQuantity { get; set; }
    public bool IsActive { get; set; } = true;

    [Required]
    public IFormFile Photo { get; set; } = null!;
}

public class ProductResModel
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = null!;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
    public string? ImageUrl { get; set; }
    public string? ImagePublicId { get; set; }
    public ImageUploadStatus ImageUploadStatus { get; set; }
    public Guid? ImageUploadOperationId { get; set; }
    public UploadNotificationInfo? UploadNotification { get; set; }
    public bool IsActive { get; set; }
}

public class ProductUpdateReqModel
{
    [Required]
    [StringLength(150)]
    public string ProductName { get; set; } = null!;
    public string? Description { get; set; }
    [Required]
    public decimal Price { get; set; }
    [Required]
    public int StockQuantity { get; set; }
    public bool IsActive { get; set; } = true;
    public IFormFile? Photo { get; set; }
}
