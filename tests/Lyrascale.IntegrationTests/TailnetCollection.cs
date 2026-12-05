namespace Lyrascale.IntegrationTests;

/// <summary>All integration tests share one in-process tailnet and run sequentially</summary>
[CollectionDefinition(Name)]
public sealed class TailnetCollection : ICollectionFixture<TailnetFixture>
{
    public const string Name = "tailnet";
}