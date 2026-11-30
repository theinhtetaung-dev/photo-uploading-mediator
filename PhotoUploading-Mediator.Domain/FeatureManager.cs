using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.WebSockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;
using PhotoUploading_Mediator.Domain.Features.Product;

namespace PhotoUploading_Mediator.Domain;

public static class FeatureManager
{
    public static void AddDomain(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<CloudinarySetting>(
            builder.Configuration.GetSection("CloudinarySettings"));
        builder.Services.AddOptions<BackgroundPhotoUploadOptions>()
            .Bind(builder.Configuration.GetSection(BackgroundPhotoUploadOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddMediatR(configuration =>
            configuration.RegisterServicesFromAssembly(typeof(FeatureManager).Assembly));
        builder.Services.AddSingleton<IProductPhotoUploadQueue, ProductPhotoUploadQueue>();
        builder.Services.AddScoped<IImageStagingService, ImageStagingService>();
        builder.Services.AddHostedService<ProductPhotoUploadWorker>();
        builder.Services.AddScoped<ICloudinaryService, CloudinaryService>();
        builder.Services.AddScoped<IProductService, ProductService>();
        builder.Services.AddDbContext<AppDbContext>(option =>
            option.UseSqlServer(builder.Configuration.GetConnectionString("DbConnection")));
    }
}
