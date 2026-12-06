using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;

namespace PhotoUploading_Mediator.Domain.Features.UploadNotifications;

public sealed record PushSubscriptionEntry(
    Guid OperationId,
    string DeviceToken,
    string Platform,
    DateTime RegisteredAtUtc);

public interface IPushSubscriptionStore
{
    PushSubscriptionEntry Register(Guid operationId, string deviceToken, string? platform);

    IReadOnlyList<PushSubscriptionEntry> Consume(Guid operationId);

    IReadOnlyList<PushSubscriptionEntry> Get(Guid operationId);
}

public sealed class InMemoryPushSubscriptionStore(
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor) : IPushSubscriptionStore
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, PushSubscriptionEntry>> _subscriptions = new();
    private readonly ConcurrentQueue<Guid> _insertionOrder = new();

    public PushSubscriptionEntry Register(Guid operationId, string deviceToken, string? platform)
    {
        var normalizedToken = deviceToken.Trim();
        var normalizedPlatform = string.IsNullOrWhiteSpace(platform) ? "unknown" : platform.Trim();
        var entry = new PushSubscriptionEntry(operationId, normalizedToken, normalizedPlatform, DateTime.UtcNow);

        var isNewOperation = false;
        var tokens = _subscriptions.GetOrAdd(operationId, _ =>
        {
            isNewOperation = true;
            return new ConcurrentDictionary<string, PushSubscriptionEntry>(StringComparer.Ordinal);
        });

        tokens[normalizedToken] = entry;

        if (isNewOperation)
        {
            _insertionOrder.Enqueue(operationId);
            EvictExcessOperations();
        }

        return entry;
    }

    public IReadOnlyList<PushSubscriptionEntry> Consume(Guid operationId)
    {
        return _subscriptions.TryRemove(operationId, out var tokens)
            ? tokens.Values.ToArray()
            : [];
    }

    public IReadOnlyList<PushSubscriptionEntry> Get(Guid operationId)
    {
        return _subscriptions.TryGetValue(operationId, out var tokens)
            ? tokens.Values.ToArray()
            : [];
    }

    private void EvictExcessOperations()
    {
        var limit = Math.Max(1, optionsMonitor.CurrentValue.Push.MaxPendingSubscriptions);
        while (_subscriptions.Count > limit && _insertionOrder.TryDequeue(out var oldestOperationId))
        {
            _subscriptions.TryRemove(oldestOperationId, out _);
        }
    }
}

public interface IPushNotificationDispatcher
{
    Task SendAsync(
        IReadOnlyList<PushSubscriptionEntry> subscriptions,
        UploadStatusNotification notification,
        CancellationToken cancellationToken = default);
}

public sealed class FcmPushNotificationDispatcher(
    HttpClient httpClient,
    IOptionsMonitor<UploadNotificationOptions> optionsMonitor,
    ILogger<FcmPushNotificationDispatcher> logger) : IPushNotificationDispatcher
{
    private const string DefaultTokenUri = "https://oauth2.googleapis.com/token";
    private const string FcmScope = "https://www.googleapis.com/auth/firebase.messaging";

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _cachedAccessToken;
    private DateTimeOffset _tokenExpiresAtUtc = DateTimeOffset.MinValue;

    public async Task SendAsync(
        IReadOnlyList<PushSubscriptionEntry> subscriptions,
        UploadStatusNotification notification,
        CancellationToken cancellationToken = default)
    {
        if (subscriptions.Count == 0)
        {
            return;
        }

        var pushOptions = optionsMonitor.CurrentValue.Push;
        if (string.IsNullOrWhiteSpace(pushOptions.ServiceAccountJsonPath))
        {
            if (pushOptions.UseSimulatedFallback)
            {
                logger.LogInformation(
                    "Simulated push notification for product {ProductId}, operation {OperationId}, status {Status}, recipients {RecipientCount}",
                    notification.ProductId,
                    notification.OperationId,
                    notification.Status,
                    subscriptions.Count);
                return;
            }

            throw new InvalidOperationException(
                "UploadNotification:Push:ServiceAccountJsonPath is required when UseSimulatedFallback is disabled.");
        }

        var credentials = await LoadServiceAccountAsync(pushOptions.ServiceAccountJsonPath, cancellationToken);
        var projectId = string.IsNullOrWhiteSpace(pushOptions.ProjectId)
            ? credentials.ProjectId
            : pushOptions.ProjectId;

        if (string.IsNullOrWhiteSpace(projectId))
        {
            throw new InvalidOperationException("Firebase project_id is missing from configuration and service account JSON.");
        }

        var accessToken = await GetAccessTokenAsync(credentials, cancellationToken);
        var endpoint = $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/messages:send";

        foreach (var subscription in subscriptions)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            var payload = BuildFcmMessage(subscription.DeviceToken, notification);
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(pushOptions.RequestTimeoutSeconds));

            using var response = await httpClient.SendAsync(request, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(timeoutCts.Token);
                logger.LogWarning(
                    "FCM push failed for operation {OperationId} on platform {Platform} ({StatusCode}): {ResponseBody}",
                    notification.OperationId,
                    subscription.Platform,
                    (int)response.StatusCode,
                    body);
            }
        }
    }

    private static object BuildFcmMessage(string deviceToken, UploadStatusNotification notification)
    {
        var title = notification.Status == ImageUploadStatus.Completed
            ? "Photo upload completed"
            : "Photo upload failed";

        var body = notification.Status == ImageUploadStatus.Completed
            ? $"Product #{notification.ProductId} photo is ready."
            : notification.ErrorMessage ?? $"Product #{notification.ProductId} photo upload failed.";

        return new
        {
            message = new
            {
                token = deviceToken,
                notification = new { title, body },
                data = new Dictionary<string, string>
                {
                    ["productId"] = notification.ProductId.ToString(),
                    ["operationId"] = notification.OperationId.ToString(),
                    ["status"] = notification.Status.ToString(),
                    ["imageUrl"] = notification.ImageUrl ?? string.Empty,
                    ["imagePublicId"] = notification.ImagePublicId ?? string.Empty,
                    ["errorMessage"] = notification.ErrorMessage ?? string.Empty,
                    ["occurredAtUtc"] = notification.OccurredAtUtc.ToString("O")
                }
            }
        };
    }

    private async Task<string> GetAccessTokenAsync(
        FirebaseServiceAccount credentials,
        CancellationToken cancellationToken)
    {
        if (_cachedAccessToken is not null && DateTimeOffset.UtcNow < _tokenExpiresAtUtc.AddSeconds(-60))
        {
            return _cachedAccessToken;
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (_cachedAccessToken is not null && DateTimeOffset.UtcNow < _tokenExpiresAtUtc.AddSeconds(-60))
            {
                return _cachedAccessToken;
            }

            var assertion = CreateSignedJwtAssertion(credentials);
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, credentials.TokenUri);
            tokenRequest.Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("grant_type", "urn:ietf:params:oauth:grant-type:jwt-bearer"),
                new KeyValuePair<string, string>("assertion", assertion)
            ]);

            using var response = await httpClient.SendAsync(tokenRequest, cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var accessToken = doc.RootElement.GetProperty("access_token").GetString()
                ?? throw new InvalidOperationException("OAuth token response did not include access_token.");
            var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var expiresElement)
                ? expiresElement.GetInt32()
                : 3600;

            _cachedAccessToken = accessToken;
            _tokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
            return accessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string CreateSignedJwtAssertion(FirebaseServiceAccount credentials)
    {
        var now = DateTimeOffset.UtcNow;
        var headerJson = JsonSerializer.Serialize(new { alg = "RS256", typ = "JWT" });
        var claimsJson = JsonSerializer.Serialize(new
        {
            iss = credentials.ClientEmail,
            scope = FcmScope,
            aud = credentials.TokenUri,
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddMinutes(55).ToUnixTimeSeconds()
        });

        var unsignedToken = $"{Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson))}.{Base64UrlEncode(Encoding.UTF8.GetBytes(claimsJson))}";

        using var rsa = RSA.Create();
        rsa.ImportFromPem(credentials.PrivateKey);
        var signature = rsa.SignData(Encoding.UTF8.GetBytes(unsignedToken), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{unsignedToken}.{Base64UrlEncode(signature)}";
    }

    private static async Task<FirebaseServiceAccount> LoadServiceAccountAsync(
        string jsonPath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(jsonPath))
        {
            throw new FileNotFoundException("Firebase service account JSON file was not found.", jsonPath);
        }

        await using var stream = File.OpenRead(jsonPath);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = doc.RootElement;

        return new FirebaseServiceAccount(
            ClientEmail: root.GetProperty("client_email").GetString()
                ?? throw new InvalidOperationException("Missing client_email in service account JSON."),
            PrivateKey: root.GetProperty("private_key").GetString()
                ?? throw new InvalidOperationException("Missing private_key in service account JSON."),
            ProjectId: root.TryGetProperty("project_id", out var proj) ? proj.GetString() : null,
            TokenUri: root.TryGetProperty("token_uri", out var uri) && !string.IsNullOrWhiteSpace(uri.GetString())
                ? uri.GetString()!
                : DefaultTokenUri);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record FirebaseServiceAccount(
        string ClientEmail,
        string PrivateKey,
        string? ProjectId,
        string TokenUri);
}

public sealed class PushUploadStatusNotifier(
    IPushSubscriptionStore subscriptionStore,
    IPushNotificationDispatcher dispatcher,
    ILogger<PushUploadStatusNotifier> logger) : IUploadStatusNotifier
{
    public UploadNotificationProvider Provider => UploadNotificationProvider.Push;

    public async Task NotifyAsync(UploadStatusNotification notification, CancellationToken cancellationToken = default)
    {
        if (!SseUploadChannelManager.IsTerminalStatus(notification.Status))
        {
            return;
        }

        var subscriptions = subscriptionStore.Consume(notification.OperationId);
        if (subscriptions.Count == 0)
        {
            logger.LogInformation(
                "No push subscriptions registered for product {ProductId}, operation {OperationId}",
                notification.ProductId,
                notification.OperationId);
            return;
        }

        await dispatcher.SendAsync(subscriptions, notification, cancellationToken);
    }
}
