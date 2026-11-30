using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace PhotoUploading_Mediator.DataAccess.AppDbContextModels;

public partial class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<TblProduct> TblProducts { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TblProduct>(entity =>
        {
            entity.HasKey(e => e.ProductId).HasName("PK__TBL_PROD__B40CC6EDF1E9F8E1");

            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysdatetime())", "DF_Product_CreatedAt");
            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Product_IsActive");
            entity.Property(e => e.ImageUploadStatus)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(ImageUploadStatus.None);
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
