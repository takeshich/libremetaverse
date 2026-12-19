using System;
using LibreMetaverse.StructuredData;

namespace LibreMetaverse
{
    public partial class Primitive
    {
        // Immutable snapshots. A missing extension is not an explicit zero UUID.
        private volatile UUID[]? faceMaterials;
        private static readonly UUID[] ClearedFaces = new UUID[TextureEntry.MAX_FACES];
        internal object? MaterialSnapshot => faceMaterials;
        internal void AssignObjectId(UUID id)
        {
            if (id != ID) faceMaterials = null;
            ID = id;
        }

        public UUID? GetFaceMaterial(int face)
        {
            var snapshot = faceMaterials;
            return snapshot != null && (uint)face < snapshot.Length ? snapshot[face] : (UUID?)null;
        }

        // Only OpenSim full updates serialize the current set with empty lists omitted.
        // A present but invalid material block is not evidence of removal.
        internal void FinishMaterialUpdate(object? previous, bool hasMaterialBlock, bool openSimFull)
        {
            if (!ReferenceEquals(previous, faceMaterials)) return;
            if (Textures?.HasRenderMaterialIds == true)
                ReadMaterialFaces(Textures);
            else if (openSimFull && !hasMaterialBlock && previous != null)
                faceMaterials = ClearedFaces;
        }

        internal void ReadMaterialFaces(TextureEntry? entry)
        {
            if (entry?.HasRenderMaterialIds != true) return;
            var ids = new UUID[TextureEntry.MAX_FACES];
            for (uint i = 0; i < ids.Length; i++) ids[i] = entry.GetFace(i).RenderMaterialID;
            faceMaterials = ids;
        }

        // OpenSim PrimitiveBaseShape.ExtraParamsToBytes: count, (face, UUID)*.
        internal void ReadMaterialFaces(byte[] data, int start, uint length)
        {
            if (length == 0 || length > data.Length - start) return;
            int count = data[start++];
            if (length != 1 + 17 * count || count > TextureEntry.MAX_FACES) return;
            var ids = new UUID[TextureEntry.MAX_FACES];
            for (int i = 0; i < count; i++, start += 17)
            {
                if (data[start] >= ids.Length) return;
                ids[data[start]] = new UUID(data, start + 1);
            }
            faceMaterials = ids;
        }
    }

    // Keep the received LLSD types, before AssetMaterial adjusts explicit defaults.
    public sealed class FaceMaterialOverride
    {
        private readonly OSDMap fields;
        public FaceMaterialOverride(OSDMap fields) => this.fields = fields;
        public OSD BaseColor => fields["bc"];
        public OSD Emission => fields["ec"];
        public OSD Metallic => fields["mf"];
        public OSD Roughness => fields["rf"];
        public OSD Cutoff => fields["ac"];
        public OSD Mode => fields["am"];
        public OSD DoubleSided => fields["ds"];
        public bool HasColor => fields.ContainsKey("bc");
        public bool HasEmission => fields.ContainsKey("ec");
        public OSD Texture(int slot) => fields["tex"] is OSDArray a && (uint)slot < a.Count ? a[slot] : new OSD();
        private OSDMap? Transform(int slot) => fields["ti"] is OSDArray a && (uint)slot < a.Count ? a[slot] as OSDMap : null;
        public OSD? Offset(int slot) => Transform(slot) is OSDMap m && m.ContainsKey("o") ? m["o"] : null;
        public OSD? Scale(int slot) => Transform(slot) is OSDMap m && m.ContainsKey("s") ? m["s"] : null;
        public OSD? Rotation(int slot) => Transform(slot)?["r"];
    }
}
