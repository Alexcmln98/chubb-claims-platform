using System.Threading.Channels;
using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace Claims.Api.Messaging;

public class MessagingOptions
{
    /// <summary>"InMemory" (default, zero setup) or "Kafka".</summary>
    public string Transport { get; set; } = "InMemory";
    public string BootstrapServers { get; set; } = "localhost:9092";
    public bool UseKafka => Transport.Equals("Kafka", StringComparison.OrdinalIgnoreCase);
}

public record BusMessage(string Topic, string Key, string Payload);

public interface IEventPublisher
{
    Task PublishAsync(BusMessage message, CancellationToken ct);
}

/// <summary>Local stand-in for Kafka so the app runs with just `dotnet run`.</summary>
public class InMemoryEventBus : IEventPublisher
{
    private readonly Channel<BusMessage> _channel = Channel.CreateUnbounded<BusMessage>();
    public ChannelReader<BusMessage> Reader => _channel.Reader;

    public Task PublishAsync(BusMessage message, CancellationToken ct) =>
        _channel.Writer.WriteAsync(message, ct).AsTask();
}

/// <summary>Real Kafka producer.</summary>
public sealed class KafkaEventPublisher : IEventPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;

    public KafkaEventPublisher(MessagingOptions options)
    {
        _producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = options.BootstrapServers,
            Acks = Acks.All,              // wait until Kafka has safely stored it
            EnableIdempotence = true,     // producer retries can't create duplicates in Kafka
        }).Build();
    }

    public async Task PublishAsync(BusMessage message, CancellationToken ct) =>
        await _producer.ProduceAsync(message.Topic, new Message<string, string> { Key = message.Key, Value = message.Payload }, ct);

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));   // send anything still buffered before shutdown
        _producer.Dispose();
    }

    /// <summary>Create topics if missing (3 partitions so claims can be processed in parallel).</summary>
    public static async Task EnsureTopicsAsync(MessagingOptions options, ILogger logger, params string[] topics)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = options.BootstrapServers }).Build();
        try
        {
            await admin.CreateTopicsAsync(topics.Select(t => new TopicSpecification
            {
                Name = t, NumPartitions = 3, ReplicationFactor = 1,
            }));
        }
        catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code is ErrorCode.TopicAlreadyExists or ErrorCode.NoError))
        {
            // already exists - fine
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not ensure Kafka topics {Topics}", string.Join(",", topics));
        }
    }
}