using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PhotoUploading_Mediator.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddProductImageUploadState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImageContentType",
                table: "TBL_PRODUCT",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageFileName",
                table: "TBL_PRODUCT",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageStagingId",
                table: "TBL_PRODUCT",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ImageUploadOperationId",
                table: "TBL_PRODUCT",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageUploadStatus",
                table: "TBL_PRODUCT",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.Sql(
                """
                UPDATE [TBL_PRODUCT]
                SET [ImageUploadStatus] = 'Completed'
                WHERE [ImageUrl] IS NOT NULL OR [ImagePublicID] IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ImageContentType", table: "TBL_PRODUCT");
            migrationBuilder.DropColumn(name: "ImageFileName", table: "TBL_PRODUCT");
            migrationBuilder.DropColumn(name: "ImageStagingId", table: "TBL_PRODUCT");
            migrationBuilder.DropColumn(name: "ImageUploadOperationId", table: "TBL_PRODUCT");
            migrationBuilder.DropColumn(name: "ImageUploadStatus", table: "TBL_PRODUCT");
        }
    }
}
