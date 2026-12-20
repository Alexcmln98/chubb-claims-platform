using Claims.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Messaging;

/// <summary>
/// Background worker: every 0.5s, send unpublished outbox rows to the bus, then mark them published.
/// At-least-once: a crash after sending but before marking = sent again (consumers de-duplicate).
/// </summary>
public class OutboxPublisher(IServiceScopeFactory scopes, IEventPublisher publisher, TimeProvider clock,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private const int BatchSize = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await PublishBatchAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Outbox publish loop failed");   // log and keep going - never kill the worker
            }
            await Task.Delay(PollInterval, stoppingToken).ContinueWith(_ => { });
        }
    }

    private async Task PublishBatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();

        var batch = await db.Outbox.Where(m => m.PublishedAt == null)
            .OrderBy(m => m.Id).Take(BatchSize).ToListAsync(ct);

        foreach (var msg in batch)
        {
            try
            {
                await publisher.PublishAsync(new BusMessage(msg.Topic, msg.Key, msg.Payload), ct);
                msg.PublishedAt = clock.GetUtcNow().UtcDateTime;
            }
            catch (Exception ex)
            {
                msg.Attempts++;
                msg.LastError = ex.Message;
                logger.LogWarning(ex, "Failed to publish outbox message {Id} ({Type})", msg.Id, msg.Type);
                break;   // stop here: don't send a later event for this claim before an earlier one
            }
        }
        if (batch.Count > 0) await db.SaveChangesAsync(ct);
    }
}