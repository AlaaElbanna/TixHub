using System.Text;
using TixHub.BuildingBlocks.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace TixHub.BuildingBlocks.Messaging;

public sealed record Message(Guid Id, string Type, string Payload, string? TraceId = null);

/// <summary>Carries a message from a module's outbox to whoever handles that type.</summary>
public interface IMessageTransport
{
    Task PublishAsync(Message message, CancellationToken cancellationToken);
}

/// <summary>A message can arrive more than once, so handling it twice must change nothing.</summary>
public interface IMessageHandler
{
    string Type { get; }

    Task HandleAsync(Message message, CancellationToken cancellationToken);
}

internal sealed class MessageDispatcher(IServiceScopeFactory scopes)
{
    public async Task DispatchAsync(Message message, CancellationToken cancellationToken)
    {
        using var activity = Tracing.Continue(message.TraceId, "handle " + message.Type);
        await using var scope = scopes.CreateAsyncScope();
        var failures = new List<Exception>();
        foreach (var handler in scope.ServiceProvider.GetServices<IMessageHandler>().Where(h => h.Type == message.Type))
        {
            try
            {
                await handler.HandleAsync(message, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failures.Add(e);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(failures);
        }
    }
}

internal sealed class InProcessTransport(MessageDispatcher dispatcher) : IMessageTransport
{
    public Task PublishAsync(Message message, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(message, cancellationToken);
}

internal sealed class RabbitMqTransport(IConfiguration configuration) : IMessageTransport, IAsyncDisposable
{
    public const string Exchange = "tixhub";
    public const string Queue = "tixhub.api";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;
    private IChannel? _publisher;

    public async Task<IConnection> ConnectAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        var factory = new ConnectionFactory
        {
            Uri = new Uri(configuration["Messaging:RabbitMq"] ?? "amqp://localhost:5672"),
        };
        return _connection = await factory.CreateConnectionAsync(cancellationToken);
    }

    public static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Fanout, durable: true,
            cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(Queue, Exchange, routingKey: "", cancellationToken: cancellationToken);
    }

    public async Task PublishAsync(Message message, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_publisher is not { IsOpen: true })
            {
                var connection = await ConnectAsync(cancellationToken);
                // With confirmations, publishing fails unless the broker has taken the message.
                _publisher = await connection.CreateChannelAsync(
                    new CreateChannelOptions(true, true), cancellationToken);
                await DeclareAsync(_publisher, cancellationToken);
            }

            var properties = new BasicProperties
            {
                Persistent = true,
                MessageId = message.Id.ToString(),
                Type = message.Type,
                CorrelationId = message.TraceId,
            };
            await _publisher.BasicPublishAsync(Exchange, routingKey: "", mandatory: false, properties,
                Encoding.UTF8.GetBytes(message.Payload), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_publisher is not null)
        {
            await _publisher.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}

internal sealed class RabbitMqConsumer(
    RabbitMqTransport transport, MessageDispatcher dispatcher, ILogger<RabbitMqConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The broker may start after the API, so keep trying.
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await transport.ConnectAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await RabbitMqTransport.DeclareAsync(channel, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    var message = new Message(
                        Guid.Parse(delivery.BasicProperties.MessageId!), delivery.BasicProperties.Type!,
                        Encoding.UTF8.GetString(delivery.Body.Span), delivery.BasicProperties.CorrelationId);
                    try
                    {
                        await dispatcher.DispatchAsync(message, stoppingToken);
                        await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                    }
                    catch (Exception e)
                    {
                        logger.LogError(e, "Handling message {MessageId} failed; it will be delivered again.", message.Id);
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                        await channel.BasicNackAsync(delivery.DeliveryTag, false, true, stoppingToken);
                    }
                };

                await channel.BasicConsumeAsync(RabbitMqTransport.Queue, autoAck: false, consumer, stoppingToken);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("RabbitMQ is not reachable ({Reason}). Trying again.", e.Message);
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }
}

public static class MessagingSetup
{
    /// <summary>"Messaging:Transport" is InProcess (the default) or RabbitMq.</summary>
    public static IServiceCollection AddTixHubMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<MessageDispatcher>();
        if (string.Equals(configuration["Messaging:Transport"], "RabbitMq", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<RabbitMqTransport>();
            services.AddSingleton<IMessageTransport>(s => s.GetRequiredService<RabbitMqTransport>());
            services.AddHostedService<RabbitMqConsumer>();
        }
        else
        {
            services.AddSingleton<IMessageTransport, InProcessTransport>();
        }

        return services;
    }
}
