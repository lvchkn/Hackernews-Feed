using System.Text;
using System.Text.Json;
using Api;
using Application.Stories;
using Infrastructure.Db;
using Infrastructure.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using Xunit;

namespace Tests.Integration;

[Collection(nameof(CustomCollectionDefinition))]
public class StoryFetcherTests
{
    private readonly TestServerFixture<Program> _webAppFactory;

    public StoryFetcherTests(TestServerFixture<Program> webAppFactory)
    {
        _webAppFactory = webAppFactory;
    }

    [Fact]
    public async Task BadMessages_DoNotBlockTheQueue()
    {
        // Arrange
        CancellationToken token = TestContext.Current.CancellationToken;
        const int validStoryId = 900_002;
        var duplicate = new StoryDto { Id = 900_001, Title = "Duplicate", By = "user" };

        using var scope = _webAppFactory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await scope.ServiceProvider.GetRequiredService<IStoriesService>().AddAsync(duplicate);

        var connectionFactory = _webAppFactory.Services.GetRequiredService<IConnectionFactory>();
        using var fetcher = new StoryFetcher(
            _webAppFactory.Services.GetRequiredService<IServiceScopeFactory>(),
            connectionFactory,
            NullLogger<StoryFetcher>.Instance);

        await fetcher.StartAsync(token);
        await fetcher.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30), token); // the queue exists from here on

        await using var connection = await connectionFactory.CreateConnectionAsync(token);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: token);

        // Act - more bad messages than the prefetch limit, then a valid one
        string duplicateJson = JsonSerializer.Serialize(duplicate, JsonSerializerOptions.Web);
        string validJson = JsonSerializer.Serialize(duplicate with { Id = validStoryId, Title = "Valid" }, JsonSerializerOptions.Web);

        foreach (string message in new[] { duplicateJson, duplicateJson, "not json", "not json", validJson })
        {
            await channel.BasicPublishAsync("feed", "feed.stories", Encoding.UTF8.GetBytes(message), token);
        }

        // Assert
        var isSaved = false;
        for (var attempt = 0; attempt < 50 && !isSaved; attempt++)
        {
            await Task.Delay(200, token);
            isSaved = await dbContext.Stories.AnyAsync(s => s.Id == validStoryId, token);
        }

        Assert.True(isSaved);
    }
}
