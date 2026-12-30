using Nordigo.Gateway.Configurations;
using Nordigo.Gateway.Service;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Nordigo.Gateway.Endpoints;

public static class GraphMailNotificationEndpoints
{
    public static void MapGraphMailNotifications(WebApplication app)
    {
        app.MapPost("/api/graph/mail-notifications", HandleAsync)
            .AllowAnonymous()
            .WithTags("Graph")
            .Produces(StatusCodes.Status200OK, contentType: "text/plain")
            .Produces(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status503ServiceUnavailable);
    }

    public static async Task<IResult> HandleAsync(HttpContext context, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("GraphMailNotifications");
        logger.LogInformation("Graph mail webhook received. TraceId: {TraceId}", context.TraceIdentifier);

        if (context.Request.Query.TryGetValue("validationToken", out var token))
        {
            logger.LogInformation("Graph mail webhook validation requested. TraceId: {TraceId}", context.TraceIdentifier);
            return token.Count == 1 && !string.IsNullOrEmpty(token[0])
                ? Results.Text(token[0], "text/plain") : Results.BadRequest();
        }

        if (!context.Request.Query.TryGetValue("companyId", out var companyIds) || companyIds.Count != 1 ||
            !int.TryParse(companyIds[0], out var companyId) || companyId <= 0)
        {
            logger.LogWarning("Graph mail webhook rejected (400): companyId must be a single positive Firma ID. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.BadRequest();
        }

        if (!context.Request.HasJsonContentType())
        {
            logger.LogWarning("Graph mail webhook rejected (400): expected an application/json notification body. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.BadRequest();
        }

        NotificationBatch? batch;
        try
        {
            batch = await context.Request.ReadFromJsonAsync<NotificationBatch>(context.RequestAborted);
        }
        catch (JsonException)
        {
            logger.LogWarning("Graph mail webhook rejected (400): invalid JSON notification body. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.BadRequest();
        }

        if (batch?.Value is not { Length: > 0 } || batch.Value.Any(n => n is null))
        {
            logger.LogWarning("Graph mail webhook rejected (400): value must contain notifications. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.BadRequest();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        GraphMailNotificationSettings? settings;
        try
        {
            settings = await GraphMailNotificationQueue.ReadSettingsAsync(companyId, timeout.Token);
            if (settings is null)
            {
                logger.LogWarning("Graph mail webhook rejected (403): company is unknown or inactive. TraceId: {TraceId}", context.TraceIdentifier);
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var invalidSettings = new List<string>();
            if (string.IsNullOrWhiteSpace(settings.ClientState)) invalidSettings.Add(nameof(settings.ClientState));
            if (!Guid.TryParse(settings.TenantId, out var tenant) || tenant == Guid.Empty) invalidSettings.Add(nameof(settings.TenantId));
            if (!Guid.TryParse(settings.SubscriptionId, out var subscription) || subscription == Guid.Empty) invalidSettings.Add(nameof(settings.SubscriptionId));
            if (!Guid.TryParse(settings.MailboxId, out var mailbox) || mailbox == Guid.Empty) invalidSettings.Add(nameof(settings.MailboxId));
            if (invalidSettings.Count > 0)
            {
                logger.LogError("Graph mail webhook unavailable (503). Missing or invalid FirmaConfig fields: {Settings}. TraceId: {TraceId}",
                    string.Join(", ", invalidSettings.Select(name => "EmailRouting" + name)), context.TraceIdentifier);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            foreach (var notification in batch.Value)
            {
                if (!IsValid(notification!, settings))
                {
                    logger.LogWarning("Graph mail webhook rejected (403): notification does not match the company's subscription, tenant, mailbox, clientState or created-message resource. TraceId: {TraceId}", context.TraceIdentifier);
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }
            }
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or OperationCanceledException)
        {
            logger.LogError("Could not read email routing settings from FirmaConfig (503). TraceId: {TraceId} Failure: {Failure} SqlError: {SqlError}",
                context.TraceIdentifier, ex.GetType().Name, ex is SqlException sqlException ? sqlException.Number : (int?)null);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        try
        {
            foreach (var notification in batch.Value)
            {
                await GraphMailNotificationQueue.EnqueueAsync(settings, notification!.ResourceData!.Id!, timeout.Token);
            }
            logger.LogInformation("Graph mail webhook accepted (202). Notifications: {Count}. TraceId: {TraceId}", batch.Value.Length, context.TraceIdentifier);
            return Results.Accepted();
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or OperationCanceledException)
        {
            logger.LogWarning("Could not queue Graph notification (503). TraceId: {TraceId} Failure: {Failure} SqlError: {SqlError}",
                context.TraceIdentifier, ex.GetType().Name, ex is SqlException sqlException ? sqlException.Number : (int?)null);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    public static bool IsValid(Notification notification, GraphMailNotificationSettings settings)
    {
        if (notification.ClientState is null || string.IsNullOrEmpty(settings.ClientState) ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(notification.ClientState)),
                SHA256.HashData(Encoding.UTF8.GetBytes(settings.ClientState))) ||
            !string.Equals(notification.TenantId, settings.TenantId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(notification.SubscriptionId, settings.SubscriptionId, StringComparison.OrdinalIgnoreCase) ||
            notification.ChangeType != "created" || string.IsNullOrWhiteSpace(notification.ResourceData?.Id))
            return false;

        var parts = notification.Resource?.TrimStart('/').Split('/');
        return parts is { Length: 4 } && parts[0].Equals("users", StringComparison.OrdinalIgnoreCase) &&
            parts[1].Equals(settings.MailboxId, StringComparison.OrdinalIgnoreCase) &&
            parts[2].Equals("messages", StringComparison.OrdinalIgnoreCase) &&
            parts[3] == notification.ResourceData.Id;
    }

    public sealed class NotificationBatch
    {
        public Notification?[]? Value { get; set; }
    }

    public sealed class Notification
    {
        public string? TenantId { get; set; }
        public string? SubscriptionId { get; set; }
        public string? ClientState { get; set; }
        public string? ChangeType { get; set; }
        public string? Resource { get; set; }
        public ResourceData? ResourceData { get; set; }
    }

    public sealed class ResourceData
    {
        public string? Id { get; set; }
    }
}
