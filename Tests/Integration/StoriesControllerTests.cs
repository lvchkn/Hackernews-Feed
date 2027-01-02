using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Api;
using Application.Paging;
using Application.Stories;
using Application.Tags;
using Domain.Entities;
using Infrastructure.Db;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Tests.Integration;

[Collection(nameof(CustomCollectionDefinition))]
public class StoriesControllerTests
{
    private readonly TestServerFixture<Program> _webAppFactory;

    private readonly JsonSerializerOptions _jsonSerializerOptions = new ()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public StoriesControllerTests(TestServerFixture<Program> webAppFactory)
    {
        _webAppFactory = webAppFactory;
    }

    [Fact]
    public async Task Up_to_first_10_stories_are_returned_when_no_query_provided()
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        int storiesCount = dbContext.SeedStories();

        var expectedStories = dbContext.Stories
            .Select(s => MapToStoryDto(s))
            .ToList();

        // Act
        HttpResponseMessage response = await client.GetAsync("/api/stories", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.Equivalent(expectedStories, pagedData?.Stories);
        Assert.Equal(storiesCount, pagedData?.Stories.Count);
        // pagedData?.Stories.Should().BeEquivalentTo(expectedStories, options => options.Excluding(s => s.Rank));
        // pagedData?.Stories.Count.Should().Be(storiesCount);
    }

    [Fact]
    public async Task Stories_are_sorted_by_title_in_desc_order()
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        int storiesCount = dbContext.SeedStories();

        var expectedStories = dbContext.Stories
            .OrderByDescending(s => s.Title)
            .Select(s => MapToStoryDto(s))
            .ToList();

        // Act
        HttpResponseMessage response = await client.GetAsync("/api/stories?orderBy=title desc", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(pagedData);
        Assert.Equal(storiesCount, pagedData.Stories.Count);
        Assert.Equal(expectedStories.Select(s => s.Title), pagedData.Stories.Select(s => s.Title));
    }

    [Theory]
    [InlineData("score asc", new[] { 25, 44, 79, 250, 900 })]
    [InlineData("score desc", new[] { 900, 250, 79, 44, 25 })]
    [InlineData("title asc, score desc", new[] { 79, 250, 44, 900, 25 })]
    [InlineData("title desc, score asc", new[] { 25, 900, 44, 250, 79 })]
    public async Task Requested_order_takes_precedence_over_rank(string orderBy, int[] expectedScores)
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient().WithTestAuth();

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();
        await AssignRanksByTimeAsync(dbContext);

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?orderBy={orderBy}", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(pagedData);
        Assert.Equal(expectedScores, pagedData.Stories.Select(s => s.Score));
    }

    [Fact]
    public async Task Highest_ranked_stories_come_first_when_no_order_is_requested()
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient().WithTestAuth();

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();
        await AssignRanksByTimeAsync(dbContext);
        var orderedStories = dbContext.Stories.OrderByDescending(s => s.Rank)
            .Select(s => s.Time).ToArray();

        // Act
        HttpResponseMessage response = await client.GetAsync("/api/stories", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(pagedData);
        Assert.Equal(orderedStories, pagedData.Stories.Select(s => s.Time));
    }

    [Theory]
    [InlineData("")]
    [InlineData("score desc")]
    [InlineData("title asc, score desc")]
    [InlineData("id desc")]
    public async Task Tied_stories_are_paged_newest_id_first_without_gaps_or_repeats(string orderBy)
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient().WithTestAuth();

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.Stories.RemoveRange(dbContext.Stories);
        dbContext.Stories.AddRange(Enumerable.Range(0, 5)
            .Select(_ => new Story { By = "User", Title = "Same title", Score = 10, Time = 1 }));
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        List<int> expectedIds = await dbContext.Stories
            .OrderByDescending(s => s.Id)
            .Select(s => s.Id)
            .ToListAsync(TestContext.Current.CancellationToken);

        // Act
        var pagedIds = new List<int>();
        for (int pageNumber = 1; pageNumber <= 3; pageNumber++)
        {
            string responseJson = await client.GetStringAsync(
                $"/api/stories?orderBy={orderBy}&pageNumber={pageNumber}&pageSize=2",
                TestContext.Current.CancellationToken);
            PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

            Assert.NotNull(pagedData);
            pagedIds.AddRange(pagedData.Stories.Select(s => s.Id));
        }

        // Assert
        Assert.Equal(expectedIds, pagedIds);
    }

    [Theory]
    [InlineData("story")]
    [InlineData("sto")]
    [InlineData("or")]
    public async Task Stories_are_filtered_by_title_with_fuzzy_search(string search)
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();

        var expectedStories = dbContext.Stories
            .Where(s => EF.Functions.ILike(s.Title, $"%{search}%"))
            .Select(s => MapToStoryDto(s))
            .ToList();

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?search={search}", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.Equivalent(expectedStories, pagedData?.Stories);
        Assert.Equal(expectedStories.Count, pagedData?.Stories.Count);
    }

    [Theory]
    [InlineData("ory")]
    [InlineData("b")]
    [InlineData("A")]
    public async Task Stories_are_ordered_and_filtered(string search)
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();

        string orderBy = "score asc";
        var expectedIds = dbContext.Stories
            .Where(s => EF.Functions.ILike(s.Title, $"%{search}%"))
            .OrderBy(s => s.Score)
            .Select(s => s.Id)
            .ToList();

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?orderBy={orderBy}&search={search}", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(pagedData);
        Assert.Equal(expectedIds, pagedData.Stories.Select(s => s.Id));
    }

    [Theory]
    [InlineData(2, 2, 2, 3)]
    [InlineData(2, 1, 1, 5)]
    [InlineData(4, 2, 0, 3)]
    [InlineData(5, 1, 1, 5)]
    [InlineData(1, 5, 5, 1)]
    [InlineData(3, 2, 1, 3)]
    [InlineData(2, 3, 2, 2)]
    [InlineData(1, 3, 3, 2)]
    [InlineData(0, 2, 2, 3)]
    [InlineData(-1, 2, 2, 3)]
    [InlineData(20, 30, 0, 1)]
    [InlineData(20, 3, 0, 2)]
    [InlineData(-20, 3, 3, 2)]
    [InlineData(-20, 30, 5, 1)]
    public async Task Pagination_Works(int pageNumber, int pageSize, int returnedStoriesCount, int totalPagesCount)
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?pageNumber={pageNumber}&pageSize={pageSize}", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? pagedData = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.Equivalent(returnedStoriesCount, pagedData?.Stories.Count);
        Assert.Equal(totalPagesCount, pagedData?.TotalPagesCount);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 0)]
    [InlineData(2, -1)]
    [InlineData(-1, -1)]
    public async Task Pagination_Edge_Cases(int pageNumber, int pageSize)
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?pageNumber={pageNumber}&pageSize={pageSize}", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        Assert.Equal((int)response.StatusCode, root.GetProperty("status").GetInt32());
        Assert.True(root.GetProperty("title").GetString() is not null);
        Assert.True(root.GetProperty("detail").GetString() is not null);
    }

    private static async Task AssignRanksByTimeAsync(AppDbContext dbContext)
    {
        foreach (Story? story in await dbContext.Stories.ToListAsync(TestContext.Current.CancellationToken))
        {
            story.Rank = story.Time;
        }

        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static StoryDto MapToStoryDto(Story story)
    {
        return new StoryDto()
        {
            By = story.By,
            Descendants = story.Descendants,
            Id = story.Id,
            Kids = story.Kids,
            Score = story.Score,
            Time = story.Time,
            Title = story.Title,
            Url = story.Url,
            Text = story.Text,
            Tags = story.Tags
                .Select(t => new TagDto
                {
                    Name = t.Name,
                })
                .ToList(),
        };
    }

    [Fact]
    public async Task Stories_show_how_many_users_favourited_them_but_not_who()
    {
        // Arrange
        const int ownId = 12345; // the id TestAuthHandler signs in with
        HttpClient client = _webAppFactory.CreateClient().WithTestAuth();
        HttpClient anonymousClient = _webAppFactory.CreateClient();

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.SeedStories();
        dbContext.SeedUsers();

        var story = new Story { Title = "Favourited by two users", By = "User", Time = 123456 };
        dbContext.Users.First(u => u.Id != ownId).FavouriteStories.Add(story);
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        HttpResponseMessage postResponse = await client.PostAsync($"/api/user/{ownId}/favourites/{story.Id}", null, TestContext.Current.CancellationToken);
        postResponse.EnsureSuccessStatusCode();

        // Act
        const string url = "/api/stories?search=Favourited by two users";
        var ownPage = await client.GetFromJsonAsync<PagedStoriesDto>(url, TestContext.Current.CancellationToken);
        var anonymousPage = await anonymousClient.GetFromJsonAsync<PagedStoriesDto>(url, TestContext.Current.CancellationToken);
        var ownFavourites = await client.GetFromJsonAsync<List<StoryDto>>($"/api/user/{ownId}/favourites", TestContext.Current.CancellationToken);

        // Assert
        StoryDto ownView = Assert.Single(ownPage!.Stories);
        Assert.Equal([ownId], ownView.FavouritedBy);
        Assert.Equal(2, ownView.FavouritesCount);

        StoryDto anonymousView = Assert.Single(anonymousPage!.Stories);
        Assert.Empty(anonymousView.FavouritedBy);
        Assert.Equal(2, anonymousView.FavouritesCount);

        Assert.Equal(2, Assert.Single(ownFavourites!).FavouritesCount);
    }

    [Fact]
    public async Task GetStories_EmptyDb()
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        dbContext.Stories.RemoveRange(dbContext.Stories);
        dbContext.SaveChanges();

        // Act
        HttpResponseMessage response = await client.GetAsync("/api/stories", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? paged = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(paged);
        Assert.Empty(paged!.Stories);
        Assert.Equal(0, paged.TotalPagesCount);
    }

    [Fact]
    public async Task GetStories_SearchSpecialCharacters()
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        dbContext.Stories.RemoveRange(dbContext.Stories);

        var storyWithSpecialCharacters = new Story { By = "Test_User", Title = "C++ & .NET: What's new?", Score = 1, Time = 1 };
        dbContext.Stories.Add(storyWithSpecialCharacters);
        dbContext.SaveChanges();

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?search={WebUtility.UrlEncode("C++")}", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? paged = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(paged);
        Assert.Single(paged!.Stories);
        Assert.Equal(storyWithSpecialCharacters.Title, paged.Stories[0].Title);
    }

    [Fact]
    public async Task GetStories_LargePageSize_ReturnsAll()
    {
        // Arrange
        HttpClient client = _webAppFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test");

        using IServiceScope scope = _webAppFactory.Services.CreateScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        int count = dbContext.SeedStories();

        // Act
        HttpResponseMessage response = await client.GetAsync($"/api/stories?pageSize=100", TestContext.Current.CancellationToken);
        string responseJson = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        PagedStoriesDto? paged = JsonSerializer.Deserialize<PagedStoriesDto>(responseJson, _jsonSerializerOptions);

        // Assert
        Assert.NotNull(paged);
        Assert.Equal(count, paged!.Stories.Count);
        Assert.Equal(1, paged.TotalPagesCount);
    }
}
