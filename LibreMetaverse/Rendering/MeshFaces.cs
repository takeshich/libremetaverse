using System;
using System.Collections.Generic;
using LibreMetaverse.StructuredData;

namespace LibreMetaverse.Rendering
{
    /// <summary>Decode the geometry of one mesh LOD. The source remains available for skin and weight data.</summary>
    public static class MeshFaces
    {
        private static byte[] Bytes(OSDMap face, string key) =>
            face[key].Type == OSDType.Binary ? face[key].AsBinary() : Array.Empty<byte>();

        private static Vector3 ReadVector(OSD data)
        {
            if (!(data is OSDArray a)) return Vector3.Zero;
            float At(int i) => i < a.Count ? (float)a[i].AsReal() : 0;
            return new Vector3(At(0), At(1), At(2));
        }

        private static Vector3 Bound(OSD domain, string key) =>
            domain is OSDMap map ? ReadVector(map[key]) : Vector3.Zero;

        private static float Expand(byte[] b, int i, float min, float max) =>
            min + (b[i] | b[i + 1] << 8) / 65535f * (max - min);

        /// <summary>Keep face slots including empty ones. Missing triangles in a base face invalidate this LOD.</summary>
        public static bool TryDecode(OSDArray source, int baseFaceCount, bool mirror, bool invert, out List<Face> faces)
        {
            faces = new List<Face>();
            if (source.Count == 0 || source.Count > FacetedMesh.MaxFaces || baseFaceCount < 0) return false;
            var result = new List<Face>(source.Count);
            for (int id = 0; id < source.Count; id++)
            {
                if (!(source[id] is OSDMap map)) return false;
                var face = new Face { ID = id, Vertices = new List<Vertex>(), Indices = new List<ushort>(),
                    NormalizedScale = new Vector3(1, 1, 1) };
                var triangles = Bytes(map, "TriangleList");
                var positions = Bytes(map, "Position");
                int count = positions.Length / 6;
                int triangleCount = triangles.Length / 6;
                if (!map.ContainsKey("NoGeometry") && triangleCount == 0)
                {
                    if (!mirror && !invert && id < baseFaceCount) return false;
                    result.Add(face);
                    continue;
                }
                if (map.ContainsKey("NoGeometry") || count == 0)
                {
                    face.Vertices.Add(new Vertex());
                    face.Indices.AddRange(new ushort[] { 0, 0, 0 });
                    result.Add(face);
                    continue;
                }
                if (count > 65535 || count > FacetedMesh.MaxVerticesPerFace ||
                    triangleCount > FacetedMesh.MaxTrianglesPerFace) return false;
                if (map.ContainsKey("NormalizedScale")) face.NormalizedScale = ReadVector(map["NormalizedScale"]);
                var k = face.NormalizedScale;
                if (!FacetedMesh.IsFinite(k) || k.X == 0 || k.Y == 0 || k.Z == 0) return false;

                var normals = Bytes(map, "Normal");
                var uv = Bytes(map, "TexCoord0");
                var lo = Bound(map["PositionDomain"], "Min");
                var hi = Bound(map["PositionDomain"], "Max");
                var a = Bound(map["TexCoord0Domain"], "Min");
                var b = Bound(map["TexCoord0Domain"], "Max");
                if (normals.Length >= count * 6) face.Mask |= FaceMask.HasVertexNormals;
                if (uv.Length >= count * 4) face.Mask |= FaceMask.HasTexCoord0;
                for (int i = 0; i < count; i++)
                {
                    int p = i * 6, t = i * 4;
                    var v = new Vertex();
                    v.Position = new Vector3(Expand(positions,p,lo.X,hi.X), Expand(positions,p+2,lo.Y,hi.Y),
                        Expand(positions,p+4,lo.Z,hi.Z));
                    if (mirror) v.Position = -v.Position;
                    if (normals.Length >= p + 6)
                    {
                        v.Normal = new Vector3(Expand(normals,p,-1,1), Expand(normals,p+2,-1,1), Expand(normals,p+4,-1,1));
                        if (mirror != invert) v.Normal = -v.Normal;
                    }
                    if (uv.Length >= t + 4)
                        v.TexCoord = new Vector2(Expand(uv,t,a.X,b.X), Expand(uv,t+2,a.Y,b.Y));
                    if (!FacetedMesh.IsFinite(v.Position) || !FacetedMesh.IsFinite(v.TexCoord)) return false;
                    face.Vertices.Add(v);
                }
                for (int p = 0; p < triangleCount * 6; p += 6)
                {
                    ushort x = Utils.BytesToUInt16(triangles,p), y = Utils.BytesToUInt16(triangles,p+2),
                        z = Utils.BytesToUInt16(triangles,p+4);
                    if (x >= count || y >= count || z >= count) return false;
                    face.Indices.Add(x);
                    face.Indices.Add(mirror != invert ? z : y);
                    face.Indices.Add(mirror != invert ? y : z);
                }
                result.Add(face);
            }
            faces = result;
            return true;
        }
    }
}
