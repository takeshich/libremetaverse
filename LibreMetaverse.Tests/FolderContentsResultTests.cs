using LibreMetaverse.StructuredData;
using NUnit.Framework;

namespace LibreMetaverse.Tests
{
    public class FolderContentsResultTests
    {
        [Test]
        public void ExplicitEmptyIsDifferentFromMissingCountOrMissingChildren()
        {
            var folder = new InventoryFolder(UUID.Random()) { OwnerID = UUID.Random() };
            var data = new OSDMap { ["folder_id"] = folder.UUID, ["owner_id"] = folder.OwnerID };
            Assert.That(FolderContentsResult.Matches(folder, data), Is.False);
            data["descendents"] = 0;
            Assert.That(FolderContentsResult.Matches(folder, data), Is.True);
            data["descendents"] = 1;
            Assert.That(FolderContentsResult.Matches(folder, data), Is.False);
            var item = new OSDMap { ["item_id"] = UUID.Random(), ["parent_id"] = folder.UUID };
            data["items"] = new OSDArray { item };
            Assert.That(FolderContentsResult.Matches(folder, data), Is.True);
            data["owner_id"] = UUID.Random();
            Assert.That(FolderContentsResult.Matches(folder, data), Is.False);
            data["owner_id"] = folder.OwnerID;
            item["parent_id"] = UUID.Random();
            Assert.That(FolderContentsResult.Matches(folder, data), Is.False);
            data["descendents"] = 0;
            Assert.That(FolderContentsResult.Matches(folder, data), Is.False);
            item["parent_id"] = folder.UUID;
            data["descendents"] = 1;
            data["items"] = new OSDArray { item, new OSDMap { ["item_id"] = UUID.Random(), ["parent_id"] = UUID.Random() } };
            Assert.That(FolderContentsResult.Matches(folder, data), Is.True);
            data["items"] = new OSDArray { item };
            data["descendents"] = 2;
            data["categories"] = new OSDArray { new OSDMap { ["category_id"] = item["item_id"], ["parent_id"] = folder.UUID } };
            Assert.That(FolderContentsResult.Matches(folder, data), Is.False);
        }
    }
}
