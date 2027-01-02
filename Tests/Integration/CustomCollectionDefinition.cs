using Api;
using Xunit;

namespace Tests.Integration;

[CollectionDefinition(nameof(CustomCollectionDefinition))]
public class CustomCollectionDefinition : ICollectionFixture<TestServerFixture<Program>>
{

}
