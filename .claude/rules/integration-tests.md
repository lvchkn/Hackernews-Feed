---
paths:
  - "Tests/Integration/**/*.cs"
---

# Integration tests

- Put `[Collection("Test server collection")]` on every test class and inject `TestServerFixture<Program>`. Don't start new containers.
- All tests share one database. Seed or clear what you need in Arrange, and don't rely on data from other tests.
- Authenticate with `client.WithTestAuth(isAdmin: true)` or `client.WithTestAuth()`.
- Pass `TestContext.Current.CancellationToken` to async calls that accept a token.
- To check order, use `Assert.Equal` on a list of ids. `Assert.Equivalent` ignores order.
