using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;
using Microsoft.AspNetCore.Http;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public class ProductDtos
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

    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

}


public class ProductCreateReqModel
{
    [Required]
    [StringLength(150)]
    public string ProductName { get; set; } = null!;
    public string? Description { get; set; }
    [Required]
    [Column(TypeName = "decimal(18, 2)")]
    public decimal Price { get; set; }
    [Required]
    public int StockQuantity { get; set; }
    public bool IsActive { get; set; } = true;

    [Required]
    public IFormFile Photo { get; set; } = null!;
}

public class  ProductResModel
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = null!;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
    public string? ImageUrl { get; set; }
    public string? ImagePublicId { get; set; }
    public ImageUploadStatus ImageUploadStatus { get; set; }
    public bool IsActive { get; set; }
}

public class ProductUpdateReqModel
{
    [Required]
    [StringLength(150)]
    public string ProductName { get; set; } = null!;
    public string? Description { get; set; }
    [Required]
    [Column(TypeName = "decimal(18, 2)")]
    public decimal Price { get; set; }
    [Required]
    public int StockQuantity { get; set; }
    public bool IsActive { get; set; } = true;
    public IFormFile? Photo { get; set; }
}
