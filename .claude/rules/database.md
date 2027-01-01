---
paths:
  - "Infrastructure/**/*.cs"
  - "Domain/Entities/**/*.cs"
---

# Database

- When an entity change affects the schema, add a migration. Never edit a migration that is already on `main`; add a new one.
- Migrations run on production at API startup. Point out any that drop data or could lock a large table.
- Tables and columns are snake_case, including in raw SQL.
- EF Core warnings throw exceptions. Use `AsSplitQuery()` when including several collections, but `AsSingleQuery()` for paged lists: if the page changes between split queries, EF Core throws `DbQueryConcurrencyException`.
- Use `AsNoTracking()` for read-only queries.
- The rank formula exists in both `Infrastructure/Db/StoryRank.cs` and the SQL in `Infrastructure/Workers/RankUpdater.cs`. Change them together.
