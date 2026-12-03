using DiscVault.Core.Catalog;

namespace DiscVault.Core.Tests;

public sealed class JsonCatalogStoreTests
{
    [Fact]
    public async Task PersistsEntriesAndKeepsDuplicatePhysicalCopies()
    {
        var path = Path.Combine(Path.GetTempPath(), $"disc-vault-{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonCatalogStore(path);
            var first = new CatalogEntry { Title = "Example Album", MediaType = "Audio CD", DiscId = "same-disc" };
            var second = new CatalogEntry { Title = "Example Album", MediaType = "Audio CD", DiscId = "same-disc" };

            await store.AddAsync(first);
            await store.AddAsync(second);

            var entries = await store.LoadAsync();
            Assert.Equal(2, entries.Count);
            Assert.NotEqual(entries[0].Id, entries[1].Id);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
