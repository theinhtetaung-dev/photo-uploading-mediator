using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.WebSockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

        builder.Services.AddScoped<ICloudinaryService, CloudinaryService>();
        builder.Services.AddScoped<IProductService, ProductService>();
        builder.Services.AddDbContext<AppDbContext>(option =>
            option.UseSqlServer(builder.Configuration.GetConnectionString("DbConnection")));
    }
}
