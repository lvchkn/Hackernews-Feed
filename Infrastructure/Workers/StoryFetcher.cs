using System.Data.Common;
using System.Text;
using System.Text.Json;
using Application.Stories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Exceptions;

namespace Infrastructure.Workers;

public class StoryFetcher : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConnectionFactory _connectionFactory;
    private readonly ILogger<StoryFetcher> _logger;
    private readonly JsonSerializerOptions _jsonSerializerOptions = new ()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true // a null in a required field is an invalid message
    };

    public StoryFetcher(IServiceScopeFactory scopeFactory,
        IConnectionFactory connectionFactory,
        ILogger<StoryFetcher> logger)
    {
        _scopeFactory = scopeFactory;
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Story fetcher executing");
        IConnection connection = await _connectionFactory.CreateConnectionAsync(stoppingToken);
        IChannel channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        const string exchangeName = "feed";
        const string queueName = "stories";
        const string routingKey = "feed.stories";

        await channel.ExchangeDeclareAsync(exchangeName, ExchangeType.Topic, cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(queueName, exclusive: false, durable: true, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(queueName, exchangeName, routingKey, cancellationToken: stoppingToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 2, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
        {
            byte[] body = eventArgs.Body.ToArray();
            string message = Encoding.UTF8.GetString(body);
            _logger.LogInformation("Message received: {Message}", message);

            // Every message must be acked or rejected. Unhandled ones count towards the prefetch
            // limit, and the client hides the exception, so the queue would silently stop.
            try
            {
                await SaveStoryAsync(message);
            }
            catch (StoryAlreadyExistsException)
            {
                _logger.LogInformation("Story is already saved, skipping the message");
            }
            catch (Exception exception) when (IsInvalidMessage(exception))
            {
                _logger.LogError(exception, "Message is invalid, dropping it: {Message}", message);
                await channel.BasicRejectAsync(eventArgs.DeliveryTag, requeue: false, cancellationToken: stoppingToken);
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Story couldn't be saved, returning the message to the queue");
                await Task.Delay(RetryDelay, stoppingToken);
                await channel.BasicRejectAsync(eventArgs.DeliveryTag, requeue: true, cancellationToken: stoppingToken);
                return;
            }

            await channel.BasicAckAsync(eventArgs.DeliveryTag, false, cancellationToken: stoppingToken);
        };

        await channel.BasicConsumeAsync(queueName, autoAck: false, consumer, cancellationToken: stoppingToken);
    }

    private async Task SaveStoryAsync(string message)
    {
        StoryDto? story = JsonSerializer.Deserialize<StoryDto>(message, _jsonSerializerOptions);

        if (story is null)
        {
            return;
        }

        using IServiceScope scope = _scopeFactory.CreateScope();
        IStoriesService storiesService = scope.ServiceProvider.GetRequiredService<IStoriesService>();

        await storiesService.AddAsync(story);
        _logger.LogInformation("Message saved: {Story}", story.ToString());
    }

    // Only messages that can never be saved count as invalid: malformed JSON, or values that Postgres
    // rejects (SQLSTATE classes 22, data exception, and 23, constraint violation).
    // EF Core wraps the database exception, so look through the inner ones too.
    private static bool IsInvalidMessage(Exception? exception)
    {
        while (exception is not null)
        {
            if (exception is JsonException or DbException { SqlState: ['2', '2' or '3', ..] })
            {
                return true;
            }

            exception = exception.InnerException;
        }

        return false;
    }
}
