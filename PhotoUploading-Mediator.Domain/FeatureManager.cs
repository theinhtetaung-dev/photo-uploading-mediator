using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using PhotoUploading_Mediator.Domain.Features.CloudinaryPhoto;
using PhotoUploading_Mediator.Domain.Features.Product;
using PhotoUploading_Mediator.Domain.Features.UploadNotifications;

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
        builder.Services.AddOptions<UploadNotificationOptions>()
            .Bind(builder.Configuration.GetSection(UploadNotificationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddMediatR(configuration =>
            configuration.RegisterServicesFromAssembly(typeof(FeatureManager).Assembly));
        builder.Services.AddSingleton<IProductPhotoUploadQueue, ProductPhotoUploadQueue>();
        builder.Services.AddScoped<IImageStagingService, ImageStagingService>();
        builder.Services.AddHostedService<ProductPhotoUploadWorker>();
        builder.Services.AddScoped<ICloudinaryService, CloudinaryService>();
        builder.Services.AddScoped<IProductService, ProductService>();

        builder.Services.AddUploadNotifications();

        builder.Services.AddDbContext<AppDbContext>(option =>
            option.UseSqlServer(builder.Configuration.GetConnectionString("DbConnection")));
    }

    public static IServiceCollection AddUploadNotifications(this IServiceCollection services)
    {
        services.AddSignalR();

        services.AddSingleton<IPushSubscriptionStore, InMemoryPushSubscriptionStore>();
        services.AddHttpClient<IPushNotificationDispatcher, FcmPushNotificationDispatcher>();
        services.AddSingleton<ISseUploadChannelManager, SseUploadChannelManager>();
        services.AddSingleton<IUploadNotificationDescriptor, UploadNotificationDescriptor>();

        services.AddKeyedScoped<IUploadStatusNotifier, PushUploadStatusNotifier>(UploadNotificationProvider.Push);
        services.AddKeyedScoped<IUploadStatusNotifier, SseUploadStatusNotifier>(UploadNotificationProvider.SSE);
        services.AddKeyedScoped<IUploadStatusNotifier, WebSocketUploadStatusNotifier>(UploadNotificationProvider.WebSocket);

        services.AddScoped<IUploadStatusNotifier, DynamicUploadStatusNotifier>();
        return services;
    }

    public static WebApplication MapDomainEndpoints(this WebApplication app)
    {
        var notificationOptions = app.Services
            .GetRequiredService<IOptions<UploadNotificationOptions>>()
            .Value;
        app.MapHub<PhotoUploadHub>(notificationOptions.WebSocket.HubPath);
        return app;
    }
}
