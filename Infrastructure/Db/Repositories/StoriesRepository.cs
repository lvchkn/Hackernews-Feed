using Application.Stories;
using Application.Filter;
using Application.Paging;
using Application.Ranking;
using Application.Sort;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Db.Repositories;

public class StoriesRepository : IStoriesRepository
{
    private readonly AppDbContext _dbContext;
    private readonly IQuerySort<Story> _querySort;
    private readonly IQueryFilter<Story> _queryFilter;
    private readonly IQueryRank<Story> _queryRank;

    public StoriesRepository(AppDbContext dbContext,
        IQuerySort<Story> storiesQuerySort,
        IQueryFilter<Story> queryFilter,
        IQueryRank<Story> queryRank)
    {
        _dbContext = dbContext;
        _querySort = storiesQuerySort;
        _queryFilter = queryFilter;
        _queryRank = queryRank;
    }

    public async Task<Story?> GetByIdAsync(int id)
    {
        Story? story = await _dbContext.Stories
            .AsNoTracking()
            .Include(s => s.Tags)
                .ThenInclude(t => t.Aliases)
            .Include(s => s.FavouritedBy)
            .AsSplitQuery()
            .SingleOrDefaultAsync(i => i.Id == id);

        return story;
    }

    private async Task<Story?> GetByIdAsyncWithTracking(int id)
    {
        Story? story = await _dbContext.Stories
            .Include(s => s.Tags)
            .Include(s => s.FavouritedBy)
            .AsSplitQuery()
            .SingleOrDefaultAsync(i => i.Id == id);

        return story;
    }

    public async Task<List<Story>> GetByAuthorAsync(string author)
    {
        List<Story> stories = await _dbContext.Stories
            .AsNoTracking()
            .Include(s => s.Tags)
            .Include(s => s.FavouritedBy)
            .AsSplitQuery()
            .Where(i => i.By == author)
            .ToListAsync();

        return stories;
    }

    public async Task<List<Story>> GetAllAsync()
    {
        List<Story> stories = await _dbContext.Stories
            .AsNoTracking()
            .Include(s => s.Tags)
            .Include(s => s.FavouritedBy)
            .AsSplitQuery()
            .ToListAsync();

        return stories;
    }

    public async Task<List<Tag>> GetTagsAsync(int storyId)
    {
        Story? story = await GetByIdAsync(storyId);

        return story?.Tags.ToList() ?? [];
    }

    public async Task<PagedStories> GetPagedAsync(IEnumerable<SortParameters> sortingParameters,
        SearchCriteria searchCriteria,
        int skip,
        int take,
        int? currentUserId)
    {
        IQueryable<Story> filteredStories = Filter(searchCriteria, currentUserId);
        var requestedOrder = sortingParameters.ToList();

        IOrderedQueryable<Story> orderedStories = requestedOrder.Count > 0
            ? Sort(filteredStories, requestedOrder)
            : Rank(filteredStories);

        // Ids are unique, so tied stories keep a fixed order across pages
        PagedStories pagedStories = await PageAsync(orderedStories.ThenByDescending(s => s.Id), skip, take);

        return pagedStories;
    }

    public async Task<bool> AddAsync(Story newStory)
    {
        Story? story = await GetByIdAsyncWithTracking(newStory.Id);

        if (story is not null)
        {
            return false;
        }

        newStory.Rank = _queryRank.CalculateRank(newStory);
        await _dbContext.Stories.AddAsync(newStory);

        await _dbContext.SaveChangesAsync();

        return true;
    }

    public async Task<bool> UpdateAsync(int id, Story updatedStory)
    {
        Story? story = await GetByIdAsyncWithTracking(id);

        if (story is null)
        {
            return false;
            //throw new NotFoundException("This story doesn't exist!");
        }

        updatedStory.Id = id;
        _dbContext.Update(updatedStory);

        await _dbContext.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        Story? story = await GetByIdAsyncWithTracking(id);

        if (story is null)
        {
            return false;
            //throw new NotFoundException("This story doesn't exist!");
        }

        _dbContext.Stories.Remove(story);
        await _dbContext.SaveChangesAsync();

        return true;
    }

    private IQueryable<Story> Filter(SearchCriteria searchCriteria, int? currentUserId)
    {
        // With split queries, the page can change between them while the background workers
        // add stories and update ranks, and EF Core throws DbQueryConcurrencyException
        IQueryable<Story> stories = _dbContext.Stories
            .TagWith("Sort and paginate")
            .AsNoTracking()
            .Include(s => s.Tags)
            .Include(s => s.FavouritedBy.Where(u => u.Id == currentUserId)) // who else did is private
            .AsSingleQuery();

        IQueryable<Story> filteredStories = _queryFilter.Filter(stories, searchCriteria);

        return filteredStories;
    }

    private IOrderedQueryable<Story> Sort(IQueryable<Story> stories, IEnumerable<SortParameters> sortingParameters)
    {
        IOrderedQueryable<Story> sortedStories = _querySort.Sort(stories, sortingParameters);
        return sortedStories;
    }

    private IOrderedQueryable<Story> Rank(IQueryable<Story> stories)
    {
        IOrderedQueryable<Story> rankedStories = stories.OrderByDescending(s => s.Rank);
        return rankedStories;
    }

    private async Task<PagedStories> PageAsync(IQueryable<Story> stories, int skip, int take)
    {
        double filteredStoriesCount = await stories.CountAsync();
        int totalPagesCount = (int)Math.Ceiling(filteredStoriesCount / take);

        var page = await stories.Skip(skip)
            .Take(take)
            .Select(s => new { Story = s, FavouritesCount = s.FavouritedBy.Count })
            .ToListAsync();

        foreach (var item in page)
        {
            item.Story.FavouritesCount = item.FavouritesCount;
        }

        return new PagedStories
        {
            Stories = page.Select(item => item.Story).ToList(),
            TotalPagesCount = totalPagesCount,
        };
    }
}
