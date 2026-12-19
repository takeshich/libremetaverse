/*
 * Copyright (c) 2026, Sjofn LLC
 * All rights reserved.
 *
 * - Redistribution and use in source and binary forms, with or without
 *   modification, are permitted provided that the following conditions are met:
 *
 * - Redistributions of source code must retain the above copyright notice, this
 *   list of conditions and the following disclaimer.
 * - Neither the name of the openmetaverse.co nor the names
 *   of its contributors may be used to endorse or promote products derived from
 *   this software without specific prior written permission.
 *
 * THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
 * AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
 * IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
 * ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
 * LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
 * CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
 * SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
 * INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
 * CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
 * ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
 * POSSIBILITY OF SUCH DAMAGE.
 */

using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Reflection;
using System.Text;
using LibreMetaverse.Assets;
using LibreMetaverse.Packets;
using LibreMetaverse.StructuredData;
using LibreMetaverse.Tests.TestHelpers;
using NUnit.Framework;

namespace LibreMetaverse.Tests
{
    /// <summary>
    /// Coverage for the GLTF material override cache fed by
    /// <see cref="GenericStreamingMethod.GltfMaterialOverride"/> messages. Verified against the
    /// reference viewer (LLGLTFMaterialList::applyOverrideMessage in llgltfmateriallist.cpp): the
    /// LLSD notation payload is {"id": local_id, "te": [face...], "od": [override...]} with "od"
    /// entries parsed via the same compact override shape as ModifyRegion's terrain overrides
    /// (LLGLTFMaterial::applyOverrideLLSD); an empty "te" array means all overrides were
    /// removed. The cache lives on <see cref="Simulator.GLTFMaterialOverrides"/>, keyed by local ID,
    /// and is authoritative even when the object itself isn't tracked yet (mirrors
    /// LLViewerRegion::cacheFullUpdateGLTFOverride/applyCacheMiscExtras).
    /// </summary>
    [TestFixture]
    public class GLTFMaterialOverrideCacheTests
    {
        private FakeGridClient _client;
        private Simulator _sim;

        [SetUp]
        public void SetUp()
        {
            _client = new FakeGridClient();
            _client.AddCapability("Placeholder", new System.Uri("http://test.invalid/placeholder"));
            _sim = _client.Network.CurrentSim;
        }

        [TearDown]
        public void TearDown()
        {
            try { _client.Dispose(); } catch { }
        }

        private static void RaiseOverrideMessage(GridClient client, Simulator sim, OSDMap payload)
        {
            var text = OSDParser.SerializeLLSDNotation(payload);
            var args = new GenericStreamingMessageEventArgs(sim, GenericStreamingMethod.GltfMaterialOverride,
                Encoding.UTF8.GetBytes(text));

            var method = typeof(NetworkManager).GetMethod("OnGenericStreamingMessage",
                BindingFlags.NonPublic | BindingFlags.Instance);
            method!.Invoke(client.Network, new object[] { args });
        }

        private static OSDMap BuildPayload(uint localId, params (int face, OSDMap? over)[] entries)
        {
            var data = new OSDMap { ["id"] = OSD.FromInteger(localId) };
            var te = new OSDArray();
            var od = new OSDArray();
            foreach (var (face, over) in entries)
            {
                te.Add(OSD.FromInteger(face));
                od.Add(over ?? new OSDMap());
            }
            data["te"] = te;
            data["od"] = od;
            return data;
        }

        [Test]
        public void MissingListPreservesTypesAndEmptyListNotifies()
        {
            int notifications = 0;
            _client.Objects.GLTFMaterialOverrideReceived += (_, _) => notifications++;
            RaiseOverrideMessage(_client, _sim, BuildPayload(42, (1, new OSDMap
                { ["bc"] = OSD.FromInteger(1), ["mf"] = OSD.FromReal(0.25) })));
            RaiseOverrideMessage(_client, _sim, new OSDMap { ["id"] = OSD.FromInteger(42) });
            var fields = _sim.GLTFMaterialOverrides[42].Fields[1];
            Assert.That(fields.HasColor);
            Assert.That(fields.BaseColor.Type, Is.EqualTo(OSDType.Integer));
            Assert.That(fields.Metallic.Type, Is.EqualTo(OSDType.Real));
            Assert.That(fields.HasEmission, Is.False);
            RaiseOverrideMessage(_client, _sim, BuildPayload(42));
            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(42), Is.False);
            Assert.That(notifications, Is.EqualTo(2));
        }

        private void Receive(Packet packet, string handler)
        {
            var method = typeof(ObjectManager).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic);
            method.Invoke(_client.Objects, new object[] { null, new PacketReceivedEventArgs(packet, _sim) });
        }

        private Primitive UpdateFaces(UUID objectId, byte[] extra)
        {
            // A default TE without face exceptions ends with one render UUID.
            // The captured updates did not carry this extension.
            var texture = new Primitive.TextureEntry(UUID.Random()).GetBytes();
            System.Array.Resize(ref texture, texture.Length - 16);
            var block = new ObjectUpdatePacket.ObjectDataBlock
            {
                ID = 42, FullID = objectId, PCode = (byte)PCode.Prim, ObjectData = new byte[60],
                NameValue = new byte[0], TextColor = new byte[4], Text = new byte[0],
                MediaURL = new byte[0], TextureEntry = texture, ExtraParams = extra,
                TextureAnim = new byte[0], PSBlock = new byte[0], Data = new byte[0]
            };
            Receive(new ObjectUpdatePacket { ObjectData = new[] { block } }, "ObjectUpdateHandler");
            var prim = _sim.ObjectsPrimitives[42];
            Assert.That(prim.Textures.HasRenderMaterialIds, Is.False);
            return prim;
        }

        private const string Local = "http://localhost:9000/";
        private const string Info = "<gridinfo><platform>OpenSim</platform></gridinfo>";

        private async Task Configure(string login, string xml = Info, bool terrain = true)
        {
            var handler = new FakeHttpMessageHandler();
            handler.AddResponse(new Uri(Local + "get_grid_info"), HttpStatusCode.OK, xml);
            using var http = new HttpClient(handler);
            var seed = new Uri(Local + "seed");
            var session = _client.Network.ActiveGrid = new GridSession();
            await session.IdentifyAsync(new Uri(login), seed, default, http);
            Assert.That(handler.CapturedRequests.Count, Is.EqualTo(login == Local ? 1 : 0));
            _client.Terrain.RequestPbrTerrain = terrain;
            _sim.SetSeedCaps(seed, true);
        }

        private void RegionEvidence()
        {
            _sim.SimVersion = "OpenSim 0.9.3.1 Nessie Dev";
            _sim.Features.SetFeatures(new HttpResponseMessage(HttpStatusCode.OK),
                OSDParser.SerializeLLSDXmlBytes(new OSDMap { ["OpenSimExtras"] = new OSDMap() }), null);
        }

        [Test]
        public async Task DiscoveryAndFirstSeedAreScopedToOneLoginAndRegion()
        {
            Assert.That(_client.Settings.Connection.AutoDetectOpenSim, Is.False);
            await Configure(Local);
            var first = _sim.Caps!;
            Assert.That(Caps.SeedCapabilities(first.RequestedVtpbr).Contains("VTPBR"), Is.True);
            Assert.That(first.OpenSimMaterialUpdates, Is.False);
            RegionEvidence();
            Assert.That(first.OpenSimMaterialUpdates, Is.True);
            _sim.SimVersion = "OpenSim 0.9.3.10";
            Assert.That(first.OpenSimMaterialUpdates, Is.False);
            var old = _sim.Features;
            _sim.SetSeedCaps(new Uri(Local + "region2"), true);
            _sim.SimVersion = "OpenSim 0.9.3.1";
            old.SetFeatures(new HttpResponseMessage(HttpStatusCode.OK),
                OSDParser.SerializeLLSDXmlBytes(new OSDMap { ["OpenSimExtras"] = new OSDMap() }), null);
            Assert.That(first.OpenSimMaterialUpdates, Is.False);
            Assert.That(_sim.Caps!.RequestedVtpbr, Is.False);
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.False);
            RegionEvidence();
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.True);
            _client.Network.ActiveGrid = new GridSession();
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.False);
            await Configure(Local, terrain: false);
            Assert.That(_sim.Caps!.RequestedVtpbr, Is.False);
            RegionEvidence();
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.True);
            foreach (var login in new[] { Settings.AgniLoginServer, Settings.AditiLoginServer })
            {
                await Configure(login);
                RegionEvidence();
                var caps = Caps.SeedCapabilities(_sim.Caps!.RequestedVtpbr);
                Assert.That(caps.Contains("VTPBR"), Is.False);
                Assert.That(caps.Contains("ModifyMaterialParams"), Is.True);
                Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.False);
            }
        }

        [Test]
        public async Task FailedDiscoveryAndLateResultsCannotEnableAnotherLogin()
        {
            var handler = new FakeHttpMessageHandler();
            using var http = new HttpClient(handler);
            var seed = new Uri(Local + "seed");
            var previous = _client.Network.ActiveGrid;
            var current = _client.Network.ActiveGrid = new GridSession();
            await current.IdentifyAsync(new Uri(Local), seed, default, http); // 404
            Assert.That(current.CanUseRegionEvidence, Is.False);
            handler.AddResponse(new Uri(Local + "get_grid_info"), HttpStatusCode.OK, Info);
            await previous.IdentifyAsync(new Uri(Local), seed, default, http);
            Assert.That(previous.CanUseRegionEvidence, Is.True);
            _client.Terrain.RequestPbrTerrain = true;
            _sim.SetSeedCaps(seed, true);
            RegionEvidence();
            Assert.That(_sim.Caps!.RequestedVtpbr, Is.False);
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.False);
            await current.IdentifyAsync(new Uri(Local), seed, new System.Threading.CancellationToken(true), http);
            Assert.That(current.CanUseRegionEvidence, Is.False);
        }

        [Test]
        public async Task ContradictoryVersionSuppressesTerrainRequest()
        {
            var handler = new FakeHttpMessageHandler();
            handler.AddResponse(new Uri(Local + "get_grid_info"), HttpStatusCode.OK, Info);
            using var http = new HttpClient(handler);
            var seed = new Uri(Local + "seed");
            await _client.Network.ActiveGrid.IdentifyAsync(new Uri(Local), seed, default, http);
            _client.Terrain.RequestPbrTerrain = true;
            _sim.SetSeedCaps(null);
            _sim.SimVersion = "Second Life";
            _sim.SetSeedCaps(seed);
            Assert.That(_sim.Caps!.RequestedVtpbr, Is.False);
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.False);
        }

        [TestCase("invalid")]
        [TestCase("<gridinfo/>")]
        [TestCase("<gridinfo><platform>Other</platform></gridinfo>")]
        [TestCase("<gridinfo><platform>OpenSim</platform><platform>Other</platform></gridinfo>")]
        [TestCase("<!DOCTYPE gridinfo><gridinfo><platform>OpenSim</platform></gridinfo>")]
        public async Task UnknownGridDoesNotOptIn(string xml)
        {
            await Configure(Local, xml);
            RegionEvidence();
            Assert.That(_sim.Caps!.RequestedVtpbr, Is.False);
            Assert.That(_sim.Caps.OpenSimMaterialUpdates, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task OnlyOpenSimFullUpdatesClearOmittedMaterials(bool openSim)
        {
            await Configure(openSim ? Local : Settings.AgniLoginServer);
            RegionEvidence();
            var id = UUID.Random();
            var material = UUID.Random();
            var assigned = new byte[25];
            new byte[] { 1,128,0,18,0,0,0,1,0 }.CopyTo(assigned,0);
            material.ToBytes(assigned,9);
            var expected = openSim ? UUID.Zero : material;
            UpdateFaces(id, assigned);
            Assert.That(UpdateFaces(id, new byte[] { 1,128,0,1,0,0,0,1 }).GetFaceMaterial(0), Is.EqualTo(material));
            // A truncated second block invalidates the preceding empty list.
            Assert.That(UpdateFaces(id, new byte[] { 2,128,0,1,0,0,0,0 }).GetFaceMaterial(0), Is.EqualTo(material));
            Assert.That(UpdateFaces(id, new byte[] { 1,48,0,255,255,255,255 }).GetFaceMaterial(0), Is.EqualTo(material));
            Assert.That(UpdateFaces(id, new byte[0]).GetFaceMaterial(0), Is.EqualTo(expected));
            UpdateFaces(id, assigned);
            var sculpt = new byte[24];
            new byte[] { 1,48,0,17,0,0,0 }.CopyTo(sculpt,0);
            id.ToBytes(sculpt,7);
            var prim = UpdateFaces(id, sculpt);
            Assert.That(prim.Sculpt.SculptTexture, Is.EqualTo(id));
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(expected));
            Assert.That(UpdateFaces(id, assigned).GetFaceMaterial(0), Is.EqualTo(material));

            // Compressed header (84), zero extra count (1), shape (23), TE length (4).
            var texture = new Primitive.TextureEntry(UUID.Random()).GetBytes();
            var data = new byte[112 + texture.Length - 16];
            id.ToBytes(data,0);
            data[16] = 42;
            data[20] = (byte)PCode.Prim;
            data[108] = (byte)(texture.Length - 16);
            System.Array.Copy(texture,0,data,112,texture.Length - 16);
            Receive(new ObjectUpdateCompressedPacket { ObjectData = new[] {
                new ObjectUpdateCompressedPacket.ObjectDataBlock { Data = data }
            } }, "ObjectUpdateCompressedHandler");
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(expected));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task TerseMovementPreservesAssignmentAndExplicitEmptyListClearsOnlyIds(bool openSim)
        {
            await Configure(openSim ? Local : Settings.AgniLoginServer);
            RegionEvidence();
            // Material fields from #333. Other object data is synthetic.
            var id = UUID.Random();
            var material = new UUID("02250522-bdf5-f384-920c-572db23893eb");
            var assigned = new byte[25];
            new byte[] { 1, 128, 0, 18, 0, 0, 0, 1, 0 }.CopyTo(assigned, 0);
            material.ToBytes(assigned, 9);
            var prim = UpdateFaces(id, assigned);
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(material));
            RaiseOverrideMessage(_client, _sim, BuildPayload(42, (0, new OSDMap { ["mf"] = OSD.FromReal(0.25) })));

            var movement = new byte[44];
            movement[0] = 42;
            movement[4] = 7;
            Receive(new ImprovedTerseObjectUpdatePacket { ObjectData = new[] {
                new ImprovedTerseObjectUpdatePacket.ObjectDataBlock { Data = movement, TextureEntry = new byte[0] }
            } }, "ImprovedTerseObjectUpdateHandler");
            Assert.That(prim.PrimData.State, Is.EqualTo(7));
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(material));

            prim = UpdateFaces(id, new byte[] { 1, 128, 0, 1, 0, 0, 0, 0 });
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(UUID.Zero));
            Assert.That(_sim.GLTFMaterialOverrides[42].Fields.ContainsKey(0), Is.True);
            prim = UpdateFaces(id, assigned);
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(material));
            Assert.That(prim.Textures.GetFace(0).MaterialOverride, Is.Not.Null);
            RaiseOverrideMessage(_client, _sim, BuildPayload(42));
            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(42), Is.False);
            Assert.That(prim.GetFaceMaterial(0), Is.EqualTo(material));
        }

        [Test]
        public void ExtraParametersReplaceOnlyOnExplicitMaterialList()
        {
            var prim = new Primitive();
            Assert.That(prim.GetFaceMaterial(3), Is.Null);
            var id = UUID.Random();
            var data = new byte[25] { 1,128,0,18,0,0,0,1,3,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0 };
            id.ToBytes(data,9);
            prim.SetExtraParamsFromBytes(data,0);
            prim.SetExtraParamsFromBytes(new byte[]{0},0);
            Assert.That(prim.GetFaceMaterial(3), Is.EqualTo(id));
            Assert.That(prim.GetFaceMaterial(2), Is.EqualTo(UUID.Zero));
            prim.SetExtraParamsFromBytes(new byte[]{1,128,0,1,0,0,0,0},0);
            Assert.That(prim.GetFaceMaterial(3), Is.EqualTo(UUID.Zero));
        }

        [Test]
        public void TextureEntryInheritsAndClearsWithoutLeakingAcrossObjectIds()
        {
            var prim = new Primitive();
            prim.AssignObjectId(UUID.Random());
            var te = new Primitive.TextureEntry(UUID.Random());
            var id = UUID.Random();
            te.DefaultTexture.RenderMaterialID = id;
            te.CreateFace(2).RenderMaterialID = UUID.Zero;
            var bytes = te.GetBytes();
            prim.ReadMaterialFaces(new Primitive.TextureEntry(bytes,0,bytes.Length));
            prim.ReadMaterialFaces(new Primitive.TextureEntry(UUID.Zero));
            Assert.That(prim.GetFaceMaterial(1), Is.EqualTo(id));
            Assert.That(prim.GetFaceMaterial(2), Is.EqualTo(UUID.Zero));
            prim.AssignObjectId(UUID.Random());
            Assert.That(prim.GetFaceMaterial(1), Is.Null);
        }

        [TestCase("1.0", true)]
        [TestCase("1.1", true)]
        [TestCase("2.0", false)]
        public void CheckMaterialEnvelope(string version, bool accepted)
        {
            var doc = new OSDMap { ["type"]="GLTF 2.0", ["version"]=version, ["data"]="{\"materials\":[{}]}" };
            var m = new AssetMaterial { AssetData=OSDParser.SerializeLLSDBinary(doc) };
            Assert.That(m.DecodeFaceMaterial(), Is.EqualTo(accepted));
        }

        private static OSDMap SimpleOverride(Color4 baseColor)
        {
            var mat = new AssetMaterial();
            mat.SetBaseColorFactor(baseColor, forOverride: true);
            return mat.ToOverrideOsd();
        }

        [Test]
        public void GenericStreamingMessage_TrackedObject_AppliesOverrideToFace()
        {
            var localId = 1001u;
            var objectId = UUID.Random();
            var prim = _client.Objects.GetPrimitive(_sim, localId, objectId, true);

            var color = new Color4(0.25f, 0.5f, 0.75f, 1f);
            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (2, SimpleOverride(color))));

            var face = prim.Textures!.GetFace(2);
            Assert.That(face.MaterialOverride, Is.Not.Null);
            Assert.That(face.MaterialOverride!.BaseColorFactor, Is.EqualTo(color));
        }

        [Test]
        public void GenericStreamingMessage_TrackedObject_CachesEntryOnSimulator()
        {
            var localId = 1002u;
            var prim = _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);

            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.White))));

            Assert.That(_sim.GLTFMaterialOverrides.TryGetValue(localId, out var entry), Is.True);
            Assert.That(entry!.ObjectID, Is.EqualTo(prim.ID));
            Assert.That(entry.FaceOverrides.ContainsKey(0), Is.True);
        }

        [Test]
        public void GenericStreamingMessage_ObjectNotYetTracked_GetPrimitiveDoesNotPrematurelyApplyOverride()
        {
            var localId = 1008u;
            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.White))));

            var prim = _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);

            // GetPrimitive must not manufacture a TextureEntry to hold the cached override --
            // packet handlers assign a freshly decoded TextureEntry to Primitive.Textures right
            // after calling GetPrimitive, which would silently discard an override applied here.
            Assert.That(prim.Textures, Is.Null);
        }

        [Test]
        public void GenericStreamingMessage_ObjectNotYetTracked_CachesAndAppliesOncePacketHandlerAssignsTextures()
        {
            var localId = 1003u;
            var objectId = UUID.Random();
            var color = new Color4(0.1f, 0.2f, 0.3f, 1f);

            // Override arrives before the object is known -- must still be cached.
            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (1, SimpleOverride(color))));

            Assert.That(_sim.ObjectsPrimitives.ContainsKey(localId), Is.False);
            Assert.That(_sim.GLTFMaterialOverrides.TryGetValue(localId, out var cached), Is.True);
            Assert.That(cached!.ObjectID, Is.EqualTo(UUID.Zero), "object ID unknown until the object shows up");

            // Object shows up afterward: GetPrimitive creates the tracked object, then (mirroring
            // ObjectUpdateHandler/ObjectUpdateCompressedHandler) the wire TextureEntry is decoded
            // and assigned to Textures -- only after that point can the cached override be
            // (re)applied without it being discarded by that assignment.
            var prim = _client.Objects.GetPrimitive(_sim, localId, objectId, true);
            prim.Textures = new Primitive.TextureEntry(UUID.Random());

            var applyMethod = typeof(ObjectManager).GetMethod("ApplyCachedGLTFMaterialOverride",
                BindingFlags.NonPublic | BindingFlags.Static);
            applyMethod!.Invoke(null, new object[] { _sim, prim });

            var face = prim.Textures!.GetFace(1);
            Assert.That(face.MaterialOverride, Is.Not.Null);
            Assert.That(face.MaterialOverride!.BaseColorFactor, Is.EqualTo(color));
            Assert.That(_sim.GLTFMaterialOverrides[localId].ObjectID, Is.EqualTo(objectId));
        }

        [Test]
        public void KillObject_RemovesCachedOverride_SoAReusedLocalIDStartsClean()
        {
            var localId = 1009u;
            _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);
            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.White))));
            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(localId), Is.True);

            var kill = new KillObjectPacket
            {
                ObjectData = new[] { new KillObjectPacket.ObjectDataBlock { ID = localId } }
            };
            var method = typeof(ObjectManager).GetMethod("KillObjectHandler",
                BindingFlags.NonPublic | BindingFlags.Instance);
            method!.Invoke(_client.Objects, new object[]
            {
                null!, new PacketReceivedEventArgs(kill, _sim)
            });

            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(localId), Is.False,
                "a stale override must not survive to be handed to whatever object reuses this local ID");
        }

        [Test]
        public void KillObject_RemovesCachedOverride_ForAnObjectThatWasNeverTracked()
        {
            var localId = 1010u;

            // The override arrives and the object is killed before any ObjectUpdate for it ever
            // lands -- ObjectsPrimitives never has an entry for this local ID at all.
            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.White))));
            Assert.That(_sim.ObjectsPrimitives.ContainsKey(localId), Is.False);
            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(localId), Is.True);

            var kill = new KillObjectPacket
            {
                ObjectData = new[] { new KillObjectPacket.ObjectDataBlock { ID = localId } }
            };
            var method = typeof(ObjectManager).GetMethod("KillObjectHandler",
                BindingFlags.NonPublic | BindingFlags.Instance);
            method!.Invoke(_client.Objects, new object[]
            {
                null!, new PacketReceivedEventArgs(kill, _sim)
            });

            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(localId), Is.False,
                "eviction must not depend on the object having been tracked in ObjectsPrimitives");
        }

        [Test]
        public void GenericStreamingMessage_EmptyTeArray_ClearsCacheAndFaceOverride()
        {
            var localId = 1004u;
            var prim = _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);

            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.White))));
            Assert.That(prim.Textures!.GetFace(0).MaterialOverride, Is.Not.Null);

            // Empty "te" array means every override was removed from this object.
            RaiseOverrideMessage(_client, _sim, new OSDMap { ["id"] = OSD.FromInteger(localId), ["te"] = new OSDArray() });

            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(localId), Is.False);
            Assert.That(prim.Textures!.GetFace(0).MaterialOverride, Is.Null);
        }

        [Test]
        public void GenericStreamingMessage_FaceDroppedFromUpdate_ClearsThatFaceOnly()
        {
            var localId = 1005u;
            var prim = _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);

            RaiseOverrideMessage(_client, _sim,
                BuildPayload(localId, (0, SimpleOverride(Color4.White)), (1, SimpleOverride(Color4.Black))));

            Assert.That(prim.Textures!.GetFace(0).MaterialOverride, Is.Not.Null);
            Assert.That(prim.Textures!.GetFace(1).MaterialOverride, Is.Not.Null);

            // Second update only carries face 0 -- face 1's override should be cleared.
            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.Black))));

            Assert.That(prim.Textures!.GetFace(0).MaterialOverride, Is.Not.Null);
            Assert.That(prim.Textures!.GetFace(1).MaterialOverride, Is.Null);
        }

        [Test]
        public void GenericStreamingMessage_RaisesGLTFMaterialOverrideReceivedEvent()
        {
            var localId = 1006u;
            _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);

            GLTFMaterialOverrideEventArgs? received = null;
            _client.Objects.GLTFMaterialOverrideReceived += (s, e) => received = e;

            RaiseOverrideMessage(_client, _sim, BuildPayload(localId, (0, SimpleOverride(Color4.White))));

            Assert.That(received, Is.Not.Null);
            Assert.That(received!.Override.LocalID, Is.EqualTo(localId));
        }

        [Test]
        public void GenericStreamingMessage_MalformedPayload_DoesNotThrow()
        {
            var args = new GenericStreamingMessageEventArgs(_sim, GenericStreamingMethod.GltfMaterialOverride,
                Encoding.UTF8.GetBytes("not valid llsd notation {{{"));

            var method = typeof(NetworkManager).GetMethod("OnGenericStreamingMessage",
                BindingFlags.NonPublic | BindingFlags.Instance);

            Assert.DoesNotThrow(() => method!.Invoke(_client.Network, new object[] { args }));
        }

        [Test]
        public void GenericStreamingMessage_UnrelatedMethod_Ignored()
        {
            var localId = 1007u;
            _client.Objects.GetPrimitive(_sim, localId, UUID.Random(), true);

            var args = new GenericStreamingMessageEventArgs(_sim, GenericStreamingMethod.Unknown,
                Encoding.UTF8.GetBytes(OSDParser.SerializeLLSDNotation(
                    BuildPayload(localId, (0, SimpleOverride(Color4.White))))));

            var method = typeof(NetworkManager).GetMethod("OnGenericStreamingMessage",
                BindingFlags.NonPublic | BindingFlags.Instance);
            method!.Invoke(_client.Network, new object[] { args });

            Assert.That(_sim.GLTFMaterialOverrides.ContainsKey(localId), Is.False);
        }
    }
}
