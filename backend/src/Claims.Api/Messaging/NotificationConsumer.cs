using System.Text.Json;
using Claims.Api.Data;
using Claims.Domain;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Messaging;

/// <summary>
/// Turns claim events into user notifications. Would be its own service in production;
/// it only talks to the rest of the system through events, so it can be lifted out unchanged.
/// </summary>
public class NotificationProjector(ClaimsDbContext db, TimeProvider clock, ILogger<NotificationProjector> logger)
{
    public const string ConsumerName = "notification-projector";

    public async Task HandleAsync(ClaimEvent ev, CancellationToken ct)
    {
        if (await db.ProcessedEvents.AnyAsync(p => p.EventId == ev.EventId && p.Consumer == ConsumerName, ct))
        {
            logger.LogInformation("Skipping duplicate event {EventId}", ev.EventId);
            return;
        }

        var currency = ev.Data.TryGetValue("currency", out var c) ? c?.ToString() : "";
        var amount = ev.Data.TryGetValue("amount", out var a) && decimal.TryParse(a?.ToString(), out var amt)
            ? $"{currency} {amt:N2}" : null;
        var reason = ev.Data.TryGetValue("reason", out var r) ? r?.ToString() : null;

        (string? Claimant, string? Handler) message = ev.Type switch
        {
            ClaimEventTypes.Submitted => ($"We've received your claim {ev.ClaimNumber}. A claims officer will pick it up shortly.", null),
            ClaimEventTypes.Assigned => ($"Your claim {ev.ClaimNumber} is now being reviewed.", $"Claim {ev.ClaimNumber} is assigned to you."),
            ClaimEventTypes.InformationRequested => ($"We need more information on claim {ev.ClaimNumber}. Please respond in the portal.", null),
            ClaimEventTypes.InformationProvided => (null, $"The claimant has responded on claim {ev.ClaimNumber}."),
            ClaimEventTypes.Approved => ($"Good news - claim {ev.ClaimNumber} has been approved for {amount}. Payment will follow.", null),
            ClaimEventTypes.Rejected => ($"Your claim {ev.ClaimNumber} has been declined. Reason: {reason}", null),
            ClaimEventTypes.Settled => ($"Payment of {amount} for claim {ev.ClaimNumber} has been made.", null),
            _ => (null, null),
        };

        var now = clock.GetUtcNow().UtcDateTime;
        if (message.Claimant is { } toClaimant) db.Notifications.Add(New(ev.ClaimantId, ev, toClaimant, now));
        if (message.Handler is { } toHandler && ev.HandlerId is { } h) db.Notifications.Add(New(h, ev, toHandler, now));

        db.ProcessedEvents.Add(new ProcessedEvent { EventId = ev.EventId, Consumer = ConsumerName, ProcessedAt = now });
        await db.SaveChangesAsync(ct);
    }

    private static Notification New(Guid userId, ClaimEvent ev, string message, DateTime now) => new()
    {
        UserId = userId, ClaimId = ev.ClaimId, ClaimNumber = ev.ClaimNumber, Message = message, CreatedAt = now,
    };
}

/// <summary>Hosts the projector on either transport: in-memory channel or a real Kafka consumer group.</summary>
public class NotificationConsumer(IServiceScopeFactory scopes, MessagingOptions options, IEventPublisher publisher,
    ILogger<NotificationConsumer> logger) : BackgroundService
{
    private const int MaxAttempts = 3;
    public const string DeadLetterTopic = ClaimsDbContext.ClaimsTopic + ".dlq";

    protected override Task ExecuteAsync(CancellationToken ct) =>
        options.UseKafka
            ? Task.Run(() => RunKafkaAsync(ct), ct)               // Kafka's Consume() blocks -> own thread
            : RunInMemoryAsync((InMemoryEventBus)publisher, ct);

    private async Task RunInMemoryAsync(InMemoryEventBus bus, CancellationToken ct)
    {
        try
        {
            await foreach (var msg in bus.Reader.ReadAllAsync(ct))
                await HandleWithRetryAsync(msg, ct);
        }
        catch (OperationCanceledException) { }
    }

    private async Task RunKafkaAsync(CancellationToken ct)
    {
        await KafkaEventPublisher.EnsureTopicsAsync(options, logger, ClaimsDbContext.ClaimsTopic, DeadLetterTopic);

        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = options.BootstrapServers,
            GroupId = NotificationProjector.ConsumerName,   // Kafka tracks THIS group's read position
            AutoOffsetReset = AutoOffsetReset.Earliest,     // first run: start from the beginning
            EnableAutoCommit = false,                       // we commit ourselves, AFTER handling
        }).Build();
        consumer.Subscribe(ClaimsDbContext.ClaimsTopic);
        logger.LogInformation("Kafka consumer {Group} subscribed to {Topic}", NotificationProjector.ConsumerName, ClaimsDbContext.ClaimsTopic);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = consumer.Consume(ct);
                await HandleWithRetryAsync(new BusMessage(result.Topic, result.Message.Key, result.Message.Value), ct);
                consumer.Commit(result);                    // "handled up to here"
            }
            catch (OperationCanceledException) { break; }
            catch (ConsumeException ex)
            {
                logger.LogWarning(ex, "Kafka consume error");
                await Task.Delay(1000, ct).ContinueWith(_ => { });
            }
        }
        consumer.Close();   // leave the group cleanly so partitions are rebalanced fast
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
                await Task.Delay(200 * attempt, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Poison message: park it in the DLQ so it doesn't block the partition.
                logger.LogError(ex, "Giving up on message {Key}, sending to {Dlq}", msg.Key, DeadLetterTopic);
                if (options.UseKafka) await publisher.PublishAsync(msg with { Topic = DeadLetterTopic }, ct);
                return;
            }
        }
    }
}