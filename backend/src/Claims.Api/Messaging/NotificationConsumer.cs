using System.Text.Json;
using Claims.Api.Data;
using Claims.Domain;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Messaging;

/// <summary>
/// Turns claim events into user notifications. In production this would be its own service
/// (email/SMS/push). It lives in-process today but ONLY talks to the rest via events,
/// so it can be lifted out unchanged.
/// </summary>
public class NotificationProjector(ClaimsDbContext db, TimeProvider clock, ILogger<NotificationProjector> logger)
{
    public const string ConsumerName = "notification-projector";

    public async Task HandleAsync(ClaimEvent ev, CancellationToken ct)
    {
        // Idempotency: seen this event before? Skip it.
        if (await db.ProcessedEvents.AnyAsync(p => p.EventId == ev.EventId && p.Consumer == ConsumerName, ct))
        {
            logger.LogInformation("Skipping duplicate event {EventId}", ev.EventId);
            return;
        }

        var currency = ev.Data.TryGetValue("currency", out var c) ? c?.ToString() : "";
        var amount = ev.Data.TryGetValue("amount", out var a) && decimal.TryParse(a?.ToString(), out var amt)
            ? $"{currency} {amt:N2}" : null;
        var reason = ev.Data.TryGetValue("reason", out var r) ? r?.ToString() : null;

        // Who gets told what, per event type
        (string? Claimant, string? Handler) message = ev.Type switch
        {
            ClaimEventTypes.Submitted => ($"We've received your claim {ev.ClaimNumber}. A claims officer will pick it up shortly.", null),
            ClaimEventTypes.Assigned => ($"Your claim {ev.ClaimNumber} is now being reviewed.", $"Claim {ev.ClaimNumber} is assigned to you."),
            ClaimEventTypes.InformationRequested => ($"We need more information on claim {ev.ClaimNumber}. Please respond in the portal.", null),
            ClaimEventTypes.InformationProvided => (null, $"The claimant has responded on claim {ev.ClaimNumber}."),
            ClaimEventTypes.Approved => ($"Good news - claim {ev.ClaimNumber} has been approved for {amount}. Payment will follow.", null),
            ClaimEventTypes.Rejected => ($"Your claim {ev.ClaimNumber} has been declined. Reason: {reason}", null),
            ClaimEventTypes.Settled => ($"Payment of {amount} for claim {ev.ClaimNumber} has been made.", null),
            _ => (null, null),   // e.g. ReserveChanged is internal - no notification
        };

        var now = clock.GetUtcNow().UtcDateTime;
        if (message.Claimant is { } toClaimant) db.Notifications.Add(New(ev.ClaimantId, ev, toClaimant, now));
        if (message.Handler is { } toHandler && ev.HandlerId is { } h) db.Notifications.Add(New(h, ev, toHandler, now));

        db.ProcessedEvents.Add(new ProcessedEvent { EventId = ev.EventId, Consumer = ConsumerName, ProcessedAt = now });
        await db.SaveChangesAsync(ct);   // notification + "processed" marker in ONE transaction
    }

    private static Notification New(Guid userId, ClaimEvent ev, string message, DateTime now) => new()
    {
        UserId = userId, ClaimId = ev.ClaimId, ClaimNumber = ev.ClaimNumber, Message = message, CreatedAt = now,
    };
}

/// <summary>Background worker that reads the bus and hands each event to the projector.</summary>
public class NotificationConsumer(IServiceScopeFactory scopes, IEventPublisher publisher,
    ILogger<NotificationConsumer> logger) : BackgroundService
{
    private const int MaxAttempts = 3;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var bus = (InMemoryEventBus)publisher;   // Step 6b adds the Kafka path
        try
        {
            await foreach (var msg in bus.Reader.ReadAllAsync(ct))
                await HandleWithRetryAsync(msg, ct);
        }
        catch (OperationCanceledException) { }   // app shutting down
    }

    private async Task HandleWithRetryAsync(BusMessage msg, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var ev = JsonSerializer.Deserialize<ClaimEvent>(msg.Payload, JsonDefaults.Options)
                         ?? throw new InvalidOperationException("Empty event payload");
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<NotificationProjector>().HandleAsync(ev, ct);
                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Notification handling failed (attempt {Attempt}), retrying", attempt);
                await Task.Delay(200 * attempt, ct);   // short backoff: 200ms, 400ms
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Poison message: give up so one bad event doesn't block everything behind it.
                // Step 6b sends these to a dead-letter topic.
                logger.LogError(ex, "Giving up on message {Key}", msg.Key);
                return;
            }
        }
    }
}