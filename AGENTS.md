# Agent Instructions

## Project Overview
`Hackernews-Feed` is a **.NET** / **C#** backend for a custom SPA client. It receives Hackernews stories from a `RabbitMQ` queue (published by another microservice), stores them in Postgres, tags them automatically by keyword, and serves them over a REST API with filtering, sorting, paging and ranking. Users sign in with Github OAuth2 and add interests to shape their feed.

Layers:

- **Api** - Minimal API endpoints (in `Api/Controllers`), IoC container configuration, middleware
- **Application** - Services, DTOs, mappers and repository interfaces, grouped by feature (`Stories`, `Tags`, `Interests`, `Users`)
- **Infrastructure** - EF Core repositories, `DbContext`, migrations, filter, sort and rank implementations, background workers (`StoryFetcher` reads the queue, `RankUpdater` updates ranks)
- **Domain** - Domain entities
- **Shared** - Custom exceptions and constants
- **Tests** - Unit and integration tests

---
## Commands

- Build: `dotnet build`
- Run all tests: `dotnet test` (integration tests need Docker and the settings below)
- Run one test class: `dotnet test --filter "FullyQualifiedName~SortingParametersParserTests"`
- Start the local dependencies in the background: `docker compose -f docker-compose.local.yml --profile with-mq up -d`
- Stop them: `./startLocalStack.sh down with-mq`
- Run the API: `dotnet run --project Api/Api.csproj`
- Add a migration: `dotnet ef migrations add <Name> --project Infrastructure --startup-project Api`

`./startLocalStack.sh up` stays in the foreground, and starts RabbitMQ only when called as `up with-mq`. The API needs RabbitMQ at startup.

### Local settings
- `.env` (see `.env.example`) is read only by Docker Compose. The API and the tests don't load it.
- The API and the tests read `Postgres`, `RabbitMq`, `GithubAuth` and `ClientUrl` from the gitignored `Api/appsettings.development.json`, or from environment variables such as `GithubAuth__ClientId`. The keys are listed in `Api/appsettings.json`.
- Integration tests start their own Postgres and RabbitMQ containers, so they only need `GithubAuth` and `ClientUrl`.

---
## Production and Operations

Before changing Postgres versions or volumes, backups, `nginx.production.conf` or the deploy workflow, read the matching runbook in `docs/runbooks`. Also check there first when production data is missing or the API returns 502 or CORS errors.

Rules:

- Pushing to `main` is the release: if the tests pass, it **deploys to production**. Only docs-only pushes don't. Don't push to `main` unless the user asks.
- Images are tagged with the commit SHA, which the deploy passes to Compose as `FEED_TAG`. There is no version number to edit.
- EF Core migrations run automatically when the API starts, so releasing a migration applies it to the production database.
- Never treat a Postgres major version bump as a simple tag change. It needs a new volume and a dump and restore.
- Never run or suggest `docker compose down -v`, `docker volume rm` or any `prune` on the server.
- Never commit database dumps, `.env` files, hostnames or credentials.
- When a procedure changes, update its runbook in the same change.

---
## Coding Conventions
- Formatting and naming rules are in `.editorconfig`.
- Use **records** for DTOs and **classes** for entities.
- Use **dependency injection** for services. Static classes are only for endpoint groups, mappers, extension methods and pure helpers.
- Define endpoints in minimal API style, as `Map...Endpoints` extension methods in `Api/Controllers`. Don't add MVC controllers.
- Write mapping by hand as extension methods next to the feature, e.g. `Application/Stories/StoryMapper.cs`. Don't add a mapping library.
- Map every new exception type to a status code in `Api/Middleware/CustomExceptionHandler.cs`. Unmapped exceptions return 500.
- Don't add abstractions until something needs them.

When adding a feature, follow the existing path: endpoint → service → repository, with DTOs and a mapper in the feature's `Application` folder.

When fixing a bug, keep the change minimal and the current design intact.

---
## Testing
- Use **xUnit** for everything, including assertions, with an Arrange-Act-Assert structure.
- Write unit tests for pure functions. For anything that touches the API or the database, prefer integration tests using `TestServerFixture` (`WebApplicationFactory` + `testcontainers`).
- Test behavior and domain logic, not implementation details.
- If a mock is really needed, use **NSubstitute**. It isn't referenced yet, so add it to `Tests/Tests.csproj` first.
