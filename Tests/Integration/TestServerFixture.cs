using Infrastructure.Db;
using Infrastructure.Workers;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Xunit;

namespace Tests.Integration;

[UsedImplicitly]
public class TestServerFixture<T> : WebApplicationFactory<T>, IAsyncLifetime where T : class, new()
{
    private readonly PostgreSqlContainer _postgresContainer = new PostgreSqlBuilder("postgres:19.0-alpine")
        .WithDatabase("testdb")
        .WithUsername("testuser")
        .WithPassword("testpw")
        .WithExposedPort(5432)
        .WithPortBinding(5432, true)
        .WithCleanUp(true)
        .Build();

    private readonly RabbitMqContainer _rmqContainer = new RabbitMqBuilder("rabbitmq:4.2.0-alpine")
        .WithUsername("testuser")
        .WithPassword("testpw")
        .WithExposedPort(5672)
        .WithCleanUp(true)
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("development");

        var config = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")}.json", optional: true)
            .AddInMemoryCollection(new Dictionary<string, string?>()
            {
                ["RabbitMq:Username"] = "testuser",
                ["RabbitMq:Password"] = "testpw",
                ["RabbitMq:Hostname"] = "localhost",
                ["RabbitMq:Port"] = _rmqContainer.GetMappedPublicPort(5672).ToString(),

                ["Postgres:Username"] = "testuser",
                ["Postgres:Password"] = "testpw",
                ["Postgres:Host"] = "localhost",
                ["Postgres:Port"] = _postgresContainer.GetMappedPublicPort(5432).ToString(),
                ["Postgres:Database"] = "testdb"
            })
            .Build();

        builder.UseConfiguration(config);

        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<RateLimiterOptions>(options => options.GlobalLimiter = null);

            services.AddAuthentication(authOptions =>
            {
                authOptions.DefaultAuthenticateScheme = "Test";
                authOptions.DefaultChallengeScheme = "Test";
            })
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                "Test", _ => {});

            services.AddAuthorizationBuilder()
                .AddPolicy("AdminOnly", policy =>
                    policy.RequireRole("Admin"));

            var storyFetcherDescriptor = services.SingleOrDefault(s => s.ImplementationType == typeof(StoryFetcher));

            if (storyFetcherDescriptor is not null)
            {
                services.Remove(storyFetcherDescriptor);
            }

            var rankUpdaterDescriptor = services.SingleOrDefault(s => s.ImplementationType == typeof(RankUpdater));

            if (rankUpdaterDescriptor is not null)
            {
                services.Remove(rankUpdaterDescriptor);
            }

            var dbContextDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>));

            if (dbContextDescriptor is not null)
            {
                services.Remove(dbContextDescriptor);
            }

            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(_postgresContainer.GetConnectionString()));
        });
    }

    public async ValueTask  InitializeAsync()
    {
        await _postgresContainer.StartAsync();
        await _rmqContainer.StartAsync();

        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    public new async ValueTask DisposeAsync()
    {
        await _postgresContainer.DisposeAsync();
        await _rmqContainer.DisposeAsync();
        await base.DisposeAsync();
    }
}
