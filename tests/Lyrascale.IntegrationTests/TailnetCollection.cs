namespace Lyrascale.IntegrationTests;

/// <summary>所有整合測試共用一個處理序內 tailnet，依序執行</summary>
[CollectionDefinition(Name)]
public sealed class TailnetCollection : ICollectionFixture<TailnetFixture>
{
    public const string Name = "tailnet";
}