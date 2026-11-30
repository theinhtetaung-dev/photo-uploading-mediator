# Background Product Photo Upload

## Architecture

Product creation remains a service-based CRUD operation. MediatR is used only for
notifications; no commands, queries, or CQRS layer were introduced.

```mermaid
sequenceDiagram
    actor Client
    participant API as ProductsController
    participant Product as ProductService
    participant Stage as ImageStagingService
    participant DB as SQL Server
    participant Publisher as IPublisher
    participant Handler as ProductPhotoUploadRequestedHandler
    participant Queue as Bounded Channel
    participant Worker as ProductPhotoUploadWorker
    participant Cloudinary as CloudinaryService
    participant Completed as ProductPhotoUploadedHandler

    Client->>API: POST /api/products (multipart/form-data)
    API->>Product: CreateProductAsync
    Product->>Stage: Validate content and stage file
    Product->>DB: Insert product (Pending + operation ID)
    Product->>Publisher: Publish ProductPhotoUploadRequested
    Publisher->>Handler: Handle notification
    Handler->>Queue: Enqueue immutable job
    Queue-->>Handler: Job accepted
    Product-->>API: Pending product
    API-->>Client: 201 Created

    Worker->>Queue: DequeueAsync
    Worker->>DB: Verify operation; set Processing
    Worker->>Stage: Open independent staged stream
    Worker->>Cloudinary: UploadPhotoAsync(stream)
    Cloudinary-->>Worker: Secure URL + Public ID
    Worker->>Publisher: Publish ProductPhotoUploaded
    Publisher->>Completed: Handle notification
    Completed->>DB: Persist metadata; set Completed
    Worker->>Stage: Delete staged file
```

## Why these components exist

- `IPublisher` expresses event publication without exposing MediatR request/response APIs.
- `INotificationHandler<T>` runs when a notification is published; it is not a
  background worker by itself. The requested handler only transfers a job to the queue.
- The bounded `Channel<ProductPhotoUploadJob>` connects HTTP producers to the single
  background consumer. `BoundedChannelFullMode.Wait` applies backpressure and never
  silently discards a job.
- The queue is a singleton so request scopes and the hosted worker share the same channel.
- `BackgroundService.ExecuteAsync` waits asynchronously for jobs and honors host shutdown.
- The singleton worker creates an async DI scope for every job. This prevents a scoped
  `AppDbContext` from being retained or shared across jobs.
- `IFormFile` is copied to private staging storage before the response because its request
  stream is not valid after the HTTP request ends. Jobs contain only identifiers and metadata.

## Status lifecycle

`Pending -> Processing -> Completed`

Terminal upload, retry, or persistence failures become `Failed`. A new image operation gets
a new operation ID, so an older completion notification cannot overwrite it. Existing rows
with image metadata are migrated to `Completed`; other existing rows remain `None`.

## Retry and consistency behavior

Only `SystemError` upload results are retried, using the configured bounded attempt count and
delay. Validation and ordinary permanent failures are not retried. If Cloudinary succeeds but
metadata persistence fails, the worker attempts to delete the new Cloudinary asset. Cleanup
failure is logged for reconciliation.

Cancellation during host shutdown leaves persisted `Pending`/`Processing` information and the
staged file intact. On startup, the worker re-enqueues recoverable records. A record whose staged
file is missing is marked `Failed`.

## Durability limitations

`Channel<T>` is an in-memory queue. Queue contents are lost on a crash, restart, or deployment.
Startup reconciliation reduces this risk only while the local staged file remains available.
The SQL commit and channel enqueue are not atomic, and local files are not shared between app
instances or durable across ephemeral containers.

For production-grade delivery, use a transactional outbox/database-backed job table, durable
object storage, and a durable broker or separate worker. That enables atomic intent persistence,
multi-instance processing, leases, dead-letter handling, and stronger recovery guarantees.

## Configuration

`BackgroundPhotoUpload` in `appsettings.json` controls queue capacity, staging location, file and
disk limits, enqueue timeout, retry count/delay, and abandoned-file retention. Options are bound
and validated at startup. The staging directory must not be under a publicly served directory.

MediatR `12.5.0` is pinned because it supports modern .NET and is Apache-2.0 licensed. MediatR
13 and later changed to a license-key-based dual commercial/OSS model.

## API example

```bash
curl -X POST http://localhost:5000/api/products \
  -F "ProductName=Camera" \
  -F "Description=Mirrorless camera" \
  -F "Price=25000" \
  -F "StockQuantity=5" \
  -F "IsActive=true" \
  -F "Photo=@camera.png;type=image/png"
```

Initial `201 Created` response (wrapped in the existing `Result<T>` contract):

```json
{
  "isSuccess": true,
  "status": "Success",
  "message": "Product created; photo upload is pending.",
  "data": {
    "productId": 123,
    "productName": "Camera",
    "price": 25000,
    "imageUrl": null,
    "imagePublicId": null,
    "imageUploadStatus": "Pending"
  }
}
```

Call `GET /api/products/123` afterward. The status moves through `Processing` to `Completed`,
and `imageUrl`/`imagePublicId` become available. A terminal error is visible as `Failed`.

## Manual verification

1. Put development Cloudinary credentials in user secrets or environment-backed configuration.
2. Review the generated migration, then explicitly run `dotnet ef database update`; the app does
   not apply migrations automatically.
3. Run `dotnet run --project PhotoUploading-Mediator.WebAPI`.
4. Submit the multipart request above and confirm the immediate response says `Pending`.
5. Watch structured logs for enqueue, processing, Cloudinary success, persistence, and cleanup.
6. Call the existing GET endpoint until the status becomes `Completed`.
7. Test failure handling with invalid credentials and confirm the final status is `Failed`.

Do not use production credentials, production databases, or real Cloudinary uploads in automated
tests. The test project uses fakes and EF Core's in-memory provider.
