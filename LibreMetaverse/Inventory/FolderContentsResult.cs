using System.Collections.Generic;
using LibreMetaverse.StructuredData;

namespace LibreMetaverse
{
    /// <summary>Direct children and response metadata, captured before Store count adjustments.</summary>
    public sealed class FolderContentsResult
    {
        public UUID FolderID { get; }
        public UUID OwnerID { get; }
        public int Descendents { get; }
        public int? Version { get; }
        public IReadOnlyList<InventoryBase> Children { get; }

        internal FolderContentsResult(OSDMap response, List<InventoryBase> children)
        {
            FolderID = response["folder_id"];
            OwnerID = response["owner_id"];
            Descendents = response["descendents"];
            if (response["version"].Type == OSDType.Integer)
                Version = response["version"].AsInteger();
            Children = children.AsReadOnly();
        }

        internal static bool Matches(InventoryFolder request, OSDMap response)
        {
            if (response["folder_id"].AsUUID() != request.UUID ||
                response["owner_id"].AsUUID() != request.OwnerID ||
                response["descendents"].Type != OSDType.Integer) return false;

            var ids = new HashSet<UUID>();
            foreach (var key in new[] { "categories", "items" })
            {
                if (!response.TryGetValue(key, out var children)) continue;
                if (!(children is OSDArray array)) return false;
                foreach (var entry in array)
                {
                    if (!(entry is OSDMap child) || !child.ContainsKey("parent_id")) return false;
                    // Servers may include the targets of outfit links in addition to direct children.
                    if (key == "items" && child["parent_id"].AsUUID() != request.UUID)
                    {
                        if (response["descendents"].AsInteger() <= 0 || child["parent_id"].AsUUID() == UUID.Zero ||
                            child["item_id"].AsUUID() == UUID.Zero) return false;
                        continue;
                    }
                    if (child["parent_id"].AsUUID() != request.UUID) return false;
                    var id = key == "items" ? child["item_id"].AsUUID() :
                        child.TryGetValue("category_id", out var category) ? category.AsUUID() : child["folder_id"].AsUUID();
                    if (id == UUID.Zero || id == request.UUID || !ids.Add(id)) return false;
                }
            }
            return ids.Count == response["descendents"].AsInteger();
        }
    }
}
