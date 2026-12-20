using System.Threading.Channels;

namespace Claims.Api.Messaging;

public class MessagingOptions
{
    /// <summary>"InMemory" (default, zero setup) or "Kafka" (Step 6b).</summary>
    public string Transport { get; set; } = "InMemory";
    public string BootstrapServers { get; set; } = "localhost:9092";
    public bool UseKafka => Transport.Equals("Kafka", StringComparison.OrdinalIgnoreCase);
}

public record BusMessage(string Topic, string Key, string Payload);

/// <summary>Anything that can send a message. Kafka or in-memory - the rest of the app doesn't care.</summary>
public interface IEventPublisher
{
    Task PublishAsync(BusMessage message, CancellationToken ct);
}

/// <summary>
/// Local stand-in for Kafka so the app runs with just `dotnet run`.
/// Same publish/consume shape; nothing survives a restart.
/// </summary>
public class InMemoryEventBus : IEventPublisher
{
    private readonly Channel<BusMessage> _channel = Channel.CreateUnbounded<BusMessage>();
    public ChannelReader<BusMessage> Reader => _channel.Reader;

    public Task PublishAsync(BusMessage message, CancellationToken ct) =>
        _channel.Writer.WriteAsync(message, ct).AsTask();
}