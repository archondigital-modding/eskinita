// Eskinita: turns shanty assets into homes people can live in.
//
// Sources, in this order of preference:
//   1. building prefabs whose name starts with "ESK" (this kit) or "PH" (Jon's earlier set);
//   2. imported meshes named "ESK<name>_<w>x<d>" that have no building prefab yet;
//   3. small base game homes, only while there is nothing else, so the type can be tried without assets.
//
// Each becomes a copy with the game's own PlaceableZonedBuilding component. The game then treats it as a residential
// building (households, power, water, sewage, garbage, fire, rent) that needs no zoning under it, and ZoneCheckSystem never
// condemns it. Saves refer to the copies by name, so a copy's name never changes.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Colossal.Serialization.Entities;
using Eskinita.Core;
using Game;
using Game.Economy;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.Scripting;

namespace Eskinita.Homes
{
    public sealed partial class HomePrefabSystem : GameSystemBase
    {
        public const string CopyPrefix = "Eskinita Home ", InfillPrefix = "Eskinita Shack ", InfillName = "ESKSiksik", StiltName = "ESKTubigan", PlatformName = "ESKEntablado", TallName = "ESKTatlo", MixName = "ESKHalo";
        /// <summary>The house its author asked to replace, wherever it stands in one of his groups.</summary>
        private const string Replaced = "PHiskwa3flr02";
        private const int ScanEvery = 120, MaxStandIns = 16;

        private static readonly Regex LotInName = new Regex(@"(?<![0-9])([1-6])x([1-6])(?![0-9])", RegexOptions.CultureInvariant);
        /// <summary>Houses with a triangular plan: "ESKKanto45_2flr_1x1", "ESKSiksik06_30deg_2flr". The game reads these names inside the model files; the files are called ESKKanto01 and ESKKanto02.</summary>
        private static readonly Regex WedgeName = new Regex(@"^ESK(Kanto|\w*_[0-9]{2}deg)", RegexOptions.CultureInvariant);
        private static readonly Regex FloorsInName = new Regex(@"([1-9])\s?flr", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private PrefabSystem _prefabs;
        private EntityQuery _all, _zones;
        private int _tick, _seen = -1;
        private readonly Dictionary<string, HomeType> _homes = new Dictionary<string, HomeType>(StringComparer.Ordinal);
        private readonly Dictionary<string, InfillType> _infill = new Dictionary<string, InfillType>(StringComparer.Ordinal);
        private readonly HashSet<string> _kept = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _failed = new HashSet<string>(StringComparer.Ordinal);

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _all = GetEntityQuery(ComponentType.ReadOnly<PrefabData>());
            _zones = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ZoneData>());
        }

        /// <summary>Before a city loads: its save may refer to our copies.</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Scan();
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (_tick++ % ScanEvery != 0) return;
            Scan();
            KeepDry();
        }

        private void Scan()
        {
            int count = _all.CalculateEntityCount();
            if (count == _seen) return;
            try
            {
                var zone = FindZone();
                if (zone == null) return;   // base game prefabs are not loaded yet
                NarrowRoads.Ensure(_prefabs);
                var decals = new Dictionary<string, GroundDecal>(StringComparer.Ordinal); string surface = ""; int rank = int.MaxValue;
                var buildings = new List<BuildingPrefab>(); var meshes = new List<RenderPrefab>(); var standIns = new List<BuildingPrefab>();
                var stilts = new SortedDictionary<string, RenderPrefab>(StringComparer.Ordinal); var tall = new SortedDictionary<string, RenderPrefab>(StringComparer.Ordinal); var shacks = new SortedDictionary<string, RenderPrefab>(StringComparer.Ordinal); var mix = new SortedDictionary<string, RenderPrefab>(StringComparer.Ordinal); RenderPrefab platform = null;
                using (var entities = _all.ToEntityArray(Allocator.Temp))
                    foreach (var e in entities)
                    {
                        if (!_prefabs.TryGetPrefab<PrefabBase>(e, out var p) || p == null || string.IsNullOrEmpty(p.name) || p.name.StartsWith("Eskinita ", StringComparison.Ordinal)) continue;
                        if (p is SurfacePrefab)
                        {
                            for (int i = 0; i < RealVision.Surfaces.Length && i < rank; i++)
                                if (EndsWithName(p.name, RealVision.Surfaces[i]) && !p.Has<PlaceholderArea>() && !p.name.EndsWith("Placeholder", StringComparison.Ordinal)) { rank = i; surface = p.name; }
                        }
                        else if (p.name.IndexOf(" - ", StringComparison.Ordinal) > 0 && p.GetType() == typeof(StaticObjectPrefab))
                        {
                            foreach (var d in RealVision.Decals)
                                if (!decals.ContainsKey(d.name) && EndsWithName(p.name, d.name)) decals[d.name] = new GroundDecal { Prefab = p.name, Kind = d.kind, Length = d.length, Width = d.width };
                        }
                        if (p is BuildingPrefab b && b.m_Meshes != null && b.m_Meshes.Length > 0 && b.m_LotWidth > 0 && b.m_LotDepth > 0)
                        {
                            // Another pack's "PH ..." police station or terminal is a service building, not a home.
                            if (IsOurs(b.name) && !IsPart(b.name) && !b.isBuiltin && !b.Has<ServiceObject>() && OwnMeshes(b)) buildings.Add(b);
                            else if (b.isBuiltin && b.m_LotWidth <= 2 && b.m_LotDepth <= 2 && b.TryGet<SpawnableBuilding>(out var sp) && sp.m_Level == 1
                                     && sp.m_ZoneType != null && sp.m_ZoneType.m_AreaType == Game.Zones.AreaType.Residential) standIns.Add(b);
                        }
                        else if (p is RenderPrefab r && r.name.StartsWith("ESK", StringComparison.Ordinal) && r.name.IndexOf("_LOD", StringComparison.Ordinal) < 0)
                        {
                            if (r.name.StartsWith("ESKKerb", StringComparison.Ordinal)) AddInfill(r);
                            // Before the shacks: a wedge in the loose groups would change the groups that saved cities hold.
                            else if (WedgeName.IsMatch(r.name)) AddWedge(r);
                            else if (r.name.StartsWith(InfillName, StringComparison.Ordinal)) { AddInfill(r); shacks[r.name] = r; }
                            else if (r.name.StartsWith(StiltName, StringComparison.Ordinal)) stilts[r.name] = r;
                            else if (r.name.StartsWith(TallName, StringComparison.Ordinal)) tall[r.name] = r;
                            else if (r.name.StartsWith(MixName, StringComparison.Ordinal)) mix[r.name] = r;
                            else if (r.name.StartsWith(PlatformName, StringComparison.Ordinal)) platform = r;
                            else if (LotInName.IsMatch(r.name)) meshes.Add(r);
                        }
                    }

                var built = new HashSet<string>(StringComparer.Ordinal);
                _tall = new List<RenderPrefab>(tall.Values);
                var blocks = Blocks(buildings, mix.Values);
                foreach (var b in buildings)
                {
                    foreach (var m in b.m_Meshes) if (m?.m_Mesh != null) built.Add(m.m_Mesh.name);
                    if (b.m_Meshes.Length > 1) Add(b.name, () => FromOwnGroup(b, blocks), zone, own: true);
                    else Add(b.name, () => Renewed((BuildingPrefab)b.Clone(CopyPrefix + b.name)), zone);
                }
                foreach (var r in meshes)
                    if (!built.Contains(r.name)) Add(r.name, () => FromMesh(r), zone);
                Clusters(blocks, zone);
                Scattered(shacks.Values, blocks, zone);
                OnPosts(new List<RenderPrefab>(stilts.Values), platform, blocks, zone);
                KeepForSaves(platform);

                bool themed = false;
                foreach (var h in _homes.Values) themed |= h.Themed;
                // Stand-ins are also kept registered when they were used before, or an old save would lose its homes.
                standIns.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                for (int i = 0; i < standIns.Count && i < MaxStandIns; i++)
                { var b = standIns[i]; Add(b.name, () => (BuildingPrefab)b.Clone(CopyPrefix + b.name), zone, false); }

                var pool = new List<HomeType>();
                // Beside packed groups a single house on its 8 m lot is a hole. It stays registered: saves may hold it.
                bool packed = false;
                foreach (var h in _homes.Values) packed |= h.Spill > 0f;
                foreach (var h in _homes.Values) if ((h.Themed || !themed) && (!packed || h.Spill > 0f || h.Cluster || h.Own)) pool.Add(h);
                pool.AddRange(_postHomes.Values);
                pool.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab));   // same order every session: a seed keeps its layout
                HomePool.Publish(pool);
                var infill = new List<InfillType>(); InfillType kerb = null;
                foreach (var i in _infill.Values) if (i.Prefab.Contains("ESKKerb")) kerb = i; else infill.Add(i);
                LanePool.PublishKerb(kerb);
                infill.AddRange(_postInfill.Values);
                var ground = new List<GroundDecal>(decals.Values);
                ground.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab));
                LanePool.Publish(ground, surface);
                infill.Sort((a, b) => string.CompareOrdinal(a.Prefab, b.Prefab));
                HomePool.PublishInfill(infill);
                Name(pool, infill, kerb);
                _seen = _all.CalculateEntityCount();
                Mod.Log.Info($"Eskinita: {pool.Count} home types ({pool.FindAll(h => h.Cluster).Count} clusters of 9 to 36 houses, {pool.FindAll(h => h.Loose).Count} loose groups){(_postHomes.Count > 0 ? $", {_postHomes.Count} kinds of homes on posts" : "")} and {infill.Count} infill shacks ready ({(themed ? "shanty assets" : "base game stand-ins, no ESK or PH assets found")}), zone '{zone.name}'. RealVision pack: {ground.Count} of {RealVision.Decals.Length} decals, surface '{surface}'.");
            }
            catch (Exception e)
            {
                _seen = count;   // do not repeat the same failure every two seconds
                Mod.Log.Error(e, "Eskinita: looking for homes failed");
            }
        }

        /// <summary>A shack for the gaps: a plain prop of the mesh. The game reserves the mesh's own bounds, so the planner gets those.</summary>
        private void AddInfill(RenderPrefab mesh)
        {
            string name = InfillPrefix + mesh.name;
            if (_infill.ContainsKey(name) || _failed.Contains(name)) return;
            try
            {
                RegisterShack(name, mesh);
                float2 lo = mesh.bounds.min.xz, hi = mesh.bounds.max.xz;
                _infill[name] = new InfillType { Prefab = name, Size = 2f * math.max(math.abs(lo), math.abs(hi)), Floors = Floors(mesh) };
            }
            catch (Exception e)
            {
                _failed.Add(name);
                Mod.Log.Warn($"Eskinita: '{mesh.name}' is left out: {e.Message}");
            }
        }

        /// <summary>
        /// A house with a triangular plan. Its bounds hang over the lane it stands beside, and the game hides a prop whose bounds meet
        /// something: it gets a round collision shape that stays inside its walls, and stands on the middle of that circle.
        /// </summary>
        private void AddWedge(RenderPrefab mesh)
        {
            string name = InfillPrefix + mesh.name;
            if (_infill.ContainsKey(name) || _failed.Contains(name)) return;
            try
            {
                float3 middle = (mesh.bounds.min + mesh.bounds.max) * 0.5f; float2 size = (mesh.bounds.max - mesh.bounds.min).xz, at = middle.xz + Wedge.Middle(size);
                if (!_prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), name), out _))
                {
                    var p = PrefabBase.Create<StaticObjectPrefab>(name);
                    p.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = mesh, m_Position = new float3(-at.x, 0f, -at.y), m_Rotation = quaternion.identity } };
                    var placeable = p.AddComponent<PlaceableObject>(); placeable.m_ConstructionCost = 50; placeable.m_XPReward = 0;
                    var shape = p.AddComponent<CollisionVolume>(); float width = 2f * (Wedge.Radius(size) - 0.1f);
                    shape.m_Size = new float3(width, math.max(1f, mesh.bounds.max.y), width); shape.m_Circular = true; shape.m_PedestrianAvoidance = false;
                    if (!_prefabs.AddPrefab(p)) throw new InvalidOperationException("the game refused the prefab");
                }
                _infill[name] = new InfillType { Prefab = name, Size = size, Floors = Floors(mesh), Wedge = true };
            }
            catch (Exception e)
            {
                _failed.Add(name);
                Mod.Log.Warn($"Eskinita: '{mesh.name}' is left out: {e.Message}");
            }
        }

        private void RegisterShack(string name, RenderPrefab mesh)
        {
            if (_prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), name), out _)) return;
            var p = PrefabBase.Create<StaticObjectPrefab>(name);
            p.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = mesh, m_Position = default, m_Rotation = quaternion.identity } };
            var placeable = p.AddComponent<PlaceableObject>();
            placeable.m_ConstructionCost = 50;
            placeable.m_XPReward = 0;
            if (!_prefabs.AddPrefab(p)) throw new InvalidOperationException("the game refused the prefab");
        }

        /// <summary>
        /// Before the mixed houses existed, every three-floor house filled gaps, on the ground and on posts. New settlements use only
        /// some of them, but a city saved then still holds the others: unregistered, they show as checkered boxes.
        /// </summary>
        private void KeepForSaves(RenderPrefab platform)
        {
            foreach (var mesh in _tall)
            {
                string name = InfillPrefix + mesh.name;
                if (_kept.Contains(name)) continue;
                try
                {
                    RegisterShack(name, mesh);
                    if (platform == null) continue;   // its posts come with the platform, maybe in a later scan
                    for (int i = 0; i < Posts.Count; i++)
                    {
                        float height = Posts.Height(i);
                        Register(Posts.Name(name, height), n => HouseOnPosts(n, mesh, platform, height));
                    }
                    _kept.Add(name);
                }
                catch (Exception e)
                {
                    _kept.Add(name);
                    Mod.Log.Warn($"Eskinita: '{name}' of older saves is left out: {e.Message}");
                }
            }
        }

        private static StaticObjectPrefab HouseOnPosts(string name, RenderPrefab house, RenderPrefab platform, float height)
        {
            float3 middle = (house.bounds.min + house.bounds.max) * 0.5f;
            var p = PrefabBase.Create<StaticObjectPrefab>(name);
            p.m_Meshes = new[]
            {
                new ObjectMeshInfo { m_Mesh = house, m_Position = new float3(-middle.x, height, -middle.z), m_Rotation = quaternion.identity },
                new ObjectMeshInfo { m_Mesh = platform, m_Position = new float3(0f, height, 0f), m_Rotation = quaternion.identity },
            };
            var placeable = p.AddComponent<PlaceableObject>(); placeable.m_ConstructionCost = 60; placeable.m_XPReward = 0;
            return p;
        }

        /// <summary>ExtraAssetsImporter wraps a pack's own names ("... Texture37 - Road Crack ..."): match them as whole words.</summary>
        private static bool EndsWithName(string full, string name)
        {
            int at = full.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            return at >= 0 && (at == 0 || !char.IsLetterOrDigit(full[at - 1])) && (at + name.Length == full.Length || !char.IsLetterOrDigit(full[at + name.Length]));
        }

        /// <summary>False for a building put together on top of a base game one (a slum house on a garage).</summary>
        private static bool OwnMeshes(BuildingPrefab b)
        {
            foreach (var m in b.m_Meshes) if (m?.m_Mesh == null || m.m_Mesh.isBuiltin) return false;
            return true;
        }

        /// <summary>Kit pieces that are only material for groups, also when they were imported as buildings.</summary>
        private static bool IsPart(string name) => name.StartsWith(InfillName, StringComparison.Ordinal) || name.StartsWith(StiltName, StringComparison.Ordinal) || name.StartsWith(TallName, StringComparison.Ordinal) || name.StartsWith(MixName, StringComparison.Ordinal) || name.StartsWith(PlatformName, StringComparison.Ordinal);

        private static bool IsOurs(string name) =>
            name.StartsWith("ESK", StringComparison.Ordinal) || name.StartsWith("PH", StringComparison.Ordinal) && name.Length > 2 && (char.IsLetter(name[2]) || name[2] == ' ');

        private ZonePrefab FindZone()
        {
            ZonePrefab best = null; int score = -1;
            using (var zones = _zones.ToEntityArray(Allocator.Temp))
                foreach (var e in zones)
                {
                    if (!_prefabs.TryGetPrefab<ZonePrefab>(e, out var z) || z == null || !z.isBuiltin || z.m_AreaType != Game.Zones.AreaType.Residential || !z.Has<ZoneProperties>()) continue;
                    // Low rent housing: its rent ignores land value.
                    int s = (z.TryGet<ZoneProperties>(out var zp) && zp.m_IgnoreLandValue ? 4 : 0) + (z.name.IndexOf("LowRent", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 0) + (z.name.StartsWith("EU", StringComparison.Ordinal) ? 1 : 0);
                    if (s > score) { score = s; best = z; }
                }
            return best;
        }

        private BuildingPrefab FromMesh(RenderPrefab mesh)
        {
            var m = LotInName.Match(mesh.name);
            var p = PrefabBase.Create<BuildingPrefab>(CopyPrefix + mesh.name);
            p.m_LotWidth = m.Groups[1].Value[0] - '0';
            p.m_LotDepth = m.Groups[2].Value[0] - '0';
            p.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = mesh, m_Position = default, m_Rotation = quaternion.identity } };
            return p;
        }

        private void Add(string source, Func<BuildingPrefab> make, ZonePrefab zone, bool themed = true, int dwellings = 0, int floors = 0, bool own = false, bool loose = false, int households = 0)
        {
            string name = CopyPrefix + source;
            if (_homes.ContainsKey(name) || _failed.Contains(name)) return;
            try
            {
                BuildingPrefab p;
                if (_prefabs.TryGetPrefab(new PrefabID(nameof(BuildingPrefab), name), out var old) && old is BuildingPrefab had) p = had;
                else
                {
                    p = make();
                    Equip(p, source, zone, themed, households > 0 ? households : own ? Living(p) : 0);
                    if (!_prefabs.AddPrefab(p)) throw new InvalidOperationException("the game refused the prefab");
                }
                bool store = IsStore(source);
                _homes[name] = new HomeType
                {
                    Own = own, Loose = loose,
                    Spill = loose ? ClusterPacker.LooseSpill : own ? SideSpill(p) : dwellings > 0 || HomeSpecs.Find(source)?.Dwellings >= ClusterPacker.Fewest ? ClusterPacker.SideSpill : 0f,
                    Prefab = name, Width = p.m_LotWidth, Depth = p.m_LotDepth, Store = store, Themed = themed,
                    Floors = floors > 0 ? floors : Floors(source), Dwellings = math.max(dwellings, HomeSpecs.Find(source)?.Dwellings ?? p.m_Meshes.Length), Households = p.TryGet<BuildingProperties>(out var bp) ? bp.m_ResidentialProperties : 1,
                };
            }
            catch (Exception e)
            {
                _failed.Add(name);
                Mod.Log.Warn($"Eskinita: '{source}' is left out: {e.Message}");
            }
        }

        /// <summary>The single houses that the player's own buildings are made of, and this kit's shacks.</summary>
        private List<RenderPrefab> Blocks(List<BuildingPrefab> buildings, ICollection<RenderPrefab> mix)
        {
            var found = new SortedDictionary<string, RenderPrefab>(StringComparer.Ordinal);
            foreach (var b in buildings)
                foreach (var m in b.m_Meshes)
                    if (Renew(m?.m_Mesh, 0) is RenderPrefab r && Footprint(r) is var size && math.all(size >= SmallestBlock) && math.all(size <= LargestBlock)) found[r.name] = r;
            // Among houses of all heights, a few of the three-floor ones are enough: they are all the same size.
            int most = mix.Count > 0 ? 4 : _tall.Count;
            for (int i = 0; i < _tall.Count && i < most; i++) found[_tall[i].name] = _tall[i];
            foreach (var r in mix) found[r.name] = r;
            var blocks = new List<RenderPrefab>(found.Values);
            foreach (var r in blocks) AddInfill(r);   // they also fill the gaps between the lots
            return blocks;
        }

        private const float SmallestBlock = 2.2f, LargestBlock = 7.2f;
        private const int FewestBlocks = 3;
        private const string ClusterName = "Cluster ", LooseName = "Loose ";
        private static float2 Footprint(RenderPrefab mesh) => (mesh.bounds.max - mesh.bounds.min).xz;

        /// <summary>
        /// The houses of up to so many floors. Every kind of group comes in each, so that a low limit in the panel still leaves
        /// groups to choose from, and without a limit groups of different heights stand side by side.
        /// </summary>
        private static readonly (string name, int floors)[] Heights = { ("", 9), ("Three ", 3), ("Two ", 2) };

        private static List<RenderPrefab> UpTo(int floors, IEnumerable<RenderPrefab> meshes, out List<ClusterBlock> shapes, out int highest)
        {
            var some = new List<RenderPrefab>(); shapes = new List<ClusterBlock>(); highest = 1;
            foreach (var r in meshes)
            {
                int f = Floors(r); if (f > floors) continue;
                some.Add(r); shapes.Add(new ClusterBlock { Size = Footprint(r), Store = IsStore(r.name), Floors = f }); highest = math.max(highest, f);
            }
            return some;
        }

        /// <summary>Clusters of 9 to 36 homes from single houses. Names and layouts depend on the lot and number alone.</summary>
        private void Clusters(List<RenderPrefab> blocks, ZonePrefab zone)
        {
            var lots = new List<(int width, int depth, int count)>(ClusterPacker.Lots);
            lots.AddRange(ClusterPacker.Fillers);
            uint seed = 0x51u;
            foreach (var (kind, limit) in Heights)
            {
                var some = UpTo(limit, blocks, out var shapes, out int floors);
                if (some.Count < FewestBlocks || kind.Length > 0 && some.Count == blocks.Count) continue;
                foreach (var (width, depth, count) in lots)
                    for (int n = 1; n <= (kind.Length == 0 ? count : math.max(1, count - 1)); n++)
                    {
                        seed = seed * 2654435761u + 1u;
                        bool store = n == 1;
                        string source = $"{ClusterName}{kind}{width}x{depth} {(store ? "Store " : "")}{n}";
                        if (_homes.ContainsKey(CopyPrefix + source) || _failed.Contains(CopyPrefix + source)) continue;
                        var homes = ClusterPacker.Pack(width, depth, shapes, store, seed);
                        Add(source, () => FromCluster(source, width, depth, homes, some), zone, true, homes.Count, floors, households: Living(homes, shapes));
                    }
            }
        }

        /// <summary>Homes that stand apart, with crooked passages between them: the shacks that otherwise only fill gaps, and the other houses.</summary>
        private void Scattered(IEnumerable<RenderPrefab> shacks, List<RenderPrefab> blocks, ZonePrefab zone)
        {
            var all = new List<RenderPrefab>(shacks); all.AddRange(blocks);
            uint seed = 0x4Bu;
            foreach (var (kind, limit) in Heights)
            {
                var some = UpTo(limit, all, out var shapes, out int floors);
                if (some.Count < FewestBlocks || kind.Length > 0 && some.Count == all.Count) continue;
                foreach (var (width, depth, count) in ClusterPacker.LooseLots)
                    for (int n = 1; n <= (kind.Length == 0 ? count : math.max(1, count - 1)); n++)
                    {
                        seed = seed * 2654435761u + 1u;
                        string source = $"{LooseName}{kind}{width}x{depth} {(n == 1 ? "Store " : "")}{n}";
                        if (_homes.ContainsKey(CopyPrefix + source) || _failed.Contains(CopyPrefix + source)) continue;
                        var homes = ClusterPacker.Scatter(width, depth, shapes, seed); int lived = 0;
                        foreach (var h in homes) if (shapes[h.Block].Size.x * shapes[h.Block].Size.y >= ClusterPacker.SmallestHome) lived++;
                        if (lived > 0) Add(source, () => FromCluster(source, width, depth, homes, some), zone, true, lived, floors, loose: true, households: Living(homes, shapes));
                    }
            }
        }

        /// <summary>What the game shows when one is pointed at.</summary>
        private void Name(List<HomeType> homes, List<InfillType> infill, InfillType kerb)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            void Put(string prefab, bool stilts, string text)
            {
                if (!stilts) { names[prefab] = text; return; }
                for (int i = 0; i < Posts.Count; i++) names[Posts.Name(prefab, Posts.Height(i))] = text;
            }
            foreach (var h in homes) Put(h.Prefab, h.Stilts, h.Stilts ? "Homes on posts" : (h.Dwellings > 1 ? $"Informal homes ({h.Dwellings} houses)" : "Informal home") + (h.Store ? " with sari-sari store" : ""));
            foreach (var i in infill) Put(i.Prefab, i.Stilts, "Shack (scenery)");
            foreach (var k in _kept) { Put(k, false, "Shack (scenery)"); Put(k, true, "Shack (scenery)"); }
            if (kerb != null) names[kerb.Prefab] = "Broken kerb";
            Hookup.Texts.Names(names);
            var scenery = new HashSet<string>(StringComparer.Ordinal);   // what GhostSystem may remove once the game has hidden it: never a home
            foreach (var n in names) if (n.Value == "Shack (scenery)" || n.Value == "Broken kerb") scenery.Add(n.Key);
            GhostSystem.Scenery = scenery;
        }

        private List<RenderPrefab> _tall = new List<RenderPrefab>();

        private RenderPrefabBase Renew(RenderPrefabBase mesh, int which) =>
            _tall.Count > 0 && mesh != null && mesh.name.StartsWith(Replaced, StringComparison.Ordinal) ? _tall[which % _tall.Count] : mesh;

        /// <summary>The group with every old house swapped for one of the new ones of the same size. New entries: the clone may share them with the original.</summary>
        private BuildingPrefab Renewed(BuildingPrefab p)
        {
            int n = p.name.Length;
            if (_tall.Count > 0) p.m_Meshes = Array.ConvertAll(p.m_Meshes, m => m == null ? null : new ObjectMeshInfo { m_Mesh = Renew(m.m_Mesh, n++), m_Position = m.m_Position, m_Rotation = m.m_Rotation, m_RequireState = m.m_RequireState });
            return p;
        }

        private static readonly (int width, int depth, int count)[] PostLots = { (1, 2, 2), (2, 2, 2), (2, 3, 2), (3, 2, 2), (3, 3, 1), (2, 1, 2), (1, 1, 2), (2, 4, 1), (3, 4, 1), (2, 5, 1), (3, 5, 1), (2, 6, 2), (3, 6, 1) };
        private readonly List<PrefabBase> _onPosts = new List<PrefabBase>();
        private readonly Dictionary<string, HomeType> _postHomes = new Dictionary<string, HomeType>(StringComparer.Ordinal);
        private readonly Dictionary<string, InfillType> _postInfill = new Dictionary<string, InfillType>(StringComparer.Ordinal);

        /// <summary>
        /// Homes on posts, one prefab for every height. The kit's own have posts; any other house gets a platform under it. Single
        /// shacks and groups with a lot.
        /// </summary>
        private void OnPosts(List<RenderPrefab> stilts, RenderPrefab platform, List<RenderPrefab> blocks, ZonePrefab zone)
        {
            const int MostOthers = 8;
            var all = new List<RenderPrefab>(stilts);
            if (platform != null) for (int i = 0; i < blocks.Count && i < MostOthers; i++) all.Add(blocks[i]);
            if (all.Count < FewestBlocks) return;
            var shapes = new List<ClusterBlock>(); foreach (var r in all) shapes.Add(new ClusterBlock { Size = Footprint(r), Store = IsStore(r.name), Floors = Floors(r) });
            ObjectMeshInfo[] Raised(List<ClusterHome> homes, float height)
            {
                var meshes = new List<ObjectMeshInfo>();
                foreach (var h in homes)
                {
                    var m = Placed(h, all); m.m_Position.y = height; meshes.Add(m);
                    if (h.Block >= stilts.Count) meshes.Add(new ObjectMeshInfo { m_Mesh = platform, m_Position = new float3(h.Center.x, height, h.Center.y), m_Rotation = quaternion.RotateY(h.Yaw) });
                }
                return meshes.ToArray();
            }
            for (int b = 0; b < all.Count; b++)
            {
                string name = InfillPrefix + all[b].name; if (_postInfill.ContainsKey(name) || _failed.Contains(name + " Posts")) continue;
                var one = new List<ClusterHome> { new ClusterHome { Block = b } };
                bool made = true;
                for (int i = 0; i < Posts.Count && made; i++)
                {
                    float height = Posts.Height(i);
                    made = Register(Posts.Name(name, height), n =>
                    {
                        var p = PrefabBase.Create<StaticObjectPrefab>(n); p.m_Meshes = Raised(one, height);
                        var placeable = p.AddComponent<PlaceableObject>(); placeable.m_ConstructionCost = 60; placeable.m_XPReward = 0; return p;
                    });
                }
                if (made) _postInfill[name] = new InfillType { Prefab = name, Size = b < stilts.Count ? shapes[b].Size : math.max(shapes[b].Size, Footprint(platform)), Stilts = true, Floors = Floors(all[b]) }; else _failed.Add(name + " Posts");
            }
            uint seed = 0x77u;
            foreach (var (width, depth, count) in PostLots)
                for (int k = 1; k <= count; k++)
                {
                    seed = seed * 2654435761u + 1u;
                    string name = $"{CopyPrefix}Shore {width}x{depth} {k}"; if (_postHomes.ContainsKey(name) || _failed.Contains(name)) continue;
                    var homes = ClusterPacker.Pack(width, depth, shapes, false, seed); int living = Living(homes, shapes); bool made = true;
                    for (int i = 0; i < Posts.Count && made; i++)
                    {
                        float height = Posts.Height(i);
                        made = Register(Posts.Name(name, height), n =>
                        {
                            var p = PrefabBase.Create<BuildingPrefab>(n); p.m_LotWidth = width; p.m_LotDepth = depth; p.m_Meshes = Raised(homes, height);
                            Equip(p, name, zone, true, living);
                            // The ground under them stays as it is: no island in the water, no step in the slope.
                            var ground = p.AddComponent<BuildingTerraformOverride>(); ground.m_DontRaise = true; ground.m_DontLower = true;
                            return p;
                        });
                    }
                    if (made) _postHomes[name] = new HomeType { Prefab = name, Width = width, Depth = depth, Stilts = true, Floors = 1, Dwellings = homes.Count, Households = living, Spill = ClusterPacker.SideSpill }; else _failed.Add(name);
                }
        }

        /// <summary>Households in a group: by the floors of every house in it. Sheds do not count.</summary>
        private static int Living(List<ClusterHome> homes, List<ClusterBlock> shapes)
        {
            int all = 0;
            foreach (var h in homes) { var s = shapes[h.Block]; if (s.Size.x * s.Size.y >= ClusterPacker.SmallestHome) all += People.Households(s.Floors); }
            return all;
        }

        private static int Living(BuildingPrefab group)
        {
            int all = 0;
            foreach (var m in group.m_Meshes) if (m?.m_Mesh is RenderPrefab r) all += People.Households(Floors(r));
            return all;
        }

        private bool Register(string name, Func<string, PrefabBase> make)
        {
            try
            {
                foreach (var type in new[] { nameof(BuildingPrefab), nameof(StaticObjectPrefab) })
                    if (_prefabs.TryGetPrefab(new PrefabID(type, name), out var had)) { if (!_onPosts.Contains(had)) _onPosts.Add(had); return true; }
                var p = make(name);
                if (!_prefabs.AddPrefab(p)) throw new InvalidOperationException("the game refused the prefab");
                _onPosts.Add(p); return true;
            }
            catch (Exception e) { Mod.Log.Warn($"Eskinita: '{name}' is left out: {e.Message}"); return false; }
        }

        /// <summary>
        /// Tells the game that these may stand in water, as it does for its own pumping stations: else it floods every building
        /// whose foot is under water. The flag is set on the finished prefab, because the game has no component for it.
        /// </summary>
        private void KeepDry()
        {
            foreach (var p in _onPosts)
            {
                if (!_prefabs.TryGetEntity(p, out var e) || !EntityManager.HasComponent<ObjectGeometryData>(e)) continue;
                var g = EntityManager.GetComponentData<ObjectGeometryData>(e);
                if ((g.m_Flags & Game.Objects.GeometryFlags.CanSubmerge) != 0 || math.all(g.m_Size == 0f)) continue;
                g.m_Flags |= Game.Objects.GeometryFlags.CanSubmerge;
                EntityManager.SetComponentData(e, g);
            }
        }

        private static Box Ground(ObjectMeshInfo m)
        {
            var r = (RenderPrefab)m.m_Mesh; float3 middle = (r.bounds.min + r.bounds.max) * 0.5f;
            // Some of the player's groups have rotations that were never set.
            var turn = math.lengthsq(m.m_Rotation.value) > 0.5f ? math.normalize(m.m_Rotation) : quaternion.identity;
            var at = m.m_Position + math.rotate(turn, new float3(middle.x, 0f, middle.z));
            return Box.Of(at.xz, math.normalize(math.rotate(turn, new float3(0f, 0f, 1f)).xz), Footprint(r) * 0.5f);
        }

        /// <summary>How far the outer houses of a group stand over the sides of its lot.</summary>
        private static float SideSpill(BuildingPrefab p)
        {
            float most = 0f;
            foreach (var m in p.m_Meshes)
                if (m?.m_Mesh is RenderPrefab)
                { var box = Ground(m); for (int i = 0; i < 4; i++) most = math.max(most, math.abs(box.Corner(i).x)); }
            return math.clamp(most - p.m_LotWidth * SettlementPlanner.Cell * 0.5f, 0f, 2f);
        }

        /// <summary>The player's own group of houses as it is, with more of the same houses where its lot is still empty.</summary>
        private BuildingPrefab FromOwnGroup(BuildingPrefab source, List<RenderPrefab> blocks)
        {
            var p = Renewed((BuildingPrefab)source.Clone(CopyPrefix + source.name));
            var taken = new List<Box>(); var shapes = new List<ClusterBlock>();
            foreach (var m in p.m_Meshes) if (m?.m_Mesh is RenderPrefab) taken.Add(Ground(m));
            float back = ClusterPacker.OverFront(p.m_LotDepth, taken);
            if (back > 0f)
            {
                // New entries: a clone may share them with the player's own asset, which stays as it is.
                p.m_Meshes = Array.ConvertAll(p.m_Meshes, m => m == null ? null : new ObjectMeshInfo { m_Mesh = m.m_Mesh, m_Position = m.m_Position - new float3(0f, 0f, back), m_Rotation = m.m_Rotation, m_RequireState = m.m_RequireState });
                for (int i = 0; i < taken.Count; i++) { var b = taken[i]; b.Center.y -= back; taken[i] = b; }
            }
            foreach (var r in blocks) shapes.Add(new ClusterBlock { Size = Footprint(r), Store = IsStore(r.name) });
            if (shapes.Count == 0 || taken.Count == 0) return p;
            var all = new List<ObjectMeshInfo>(p.m_Meshes);
            foreach (var h in ClusterPacker.FillIn(p.m_LotWidth, p.m_LotDepth, taken, shapes, (uint)(source.name.Length * 7919 + p.m_LotDepth))) all.Add(Placed(h, blocks));
            p.m_Meshes = all.ToArray();
            return p;
        }

        private static ObjectMeshInfo Placed(ClusterHome home, List<RenderPrefab> blocks)
        {
            var mesh = blocks[home.Block]; var turn = quaternion.RotateY(home.Yaw);
            float3 middle = (mesh.bounds.min + mesh.bounds.max) * 0.5f;
            var at = new float3(home.Center.x, Sunk, home.Center.y) - math.rotate(turn, new float3(middle.x, 0f, middle.z));
            return new ObjectMeshInfo { m_Mesh = mesh, m_Position = at, m_Rotation = turn };
        }

        /// <summary>A little into the ground, so no gap shows on a slope.</summary>
        private const float Sunk = -0.2f;

        private static BuildingPrefab FromCluster(string source, int width, int depth, List<ClusterHome> homes, List<RenderPrefab> blocks)
        {
            var p = PrefabBase.Create<BuildingPrefab>(CopyPrefix + source);
            p.m_LotWidth = width;
            p.m_LotDepth = depth;
            p.m_Meshes = new ObjectMeshInfo[homes.Count];
            for (int i = 0; i < homes.Count; i++) p.m_Meshes[i] = Placed(homes[i], blocks);
            return p;
        }

        /// <summary>Floors of a mesh: in its name, or by its height without the roof.</summary>
        private static int Floors(RenderPrefab mesh)
        {
            var m = FloorsInName.Match(mesh.name);
            return m.Success ? m.Groups[1].Value[0] - '0' : mesh.name.StartsWith(TallName, StringComparison.Ordinal) ? 3 : math.clamp((int)math.round((mesh.bounds.max.y - 0.6f) / 2.45f), 1, 6);
        }

        private static int Floors(string source)
        {
            var kit = HomeSpecs.Find(source);
            if (kit != null) return kit.Floors;
            var m = FloorsInName.Match(source);
            return m.Success ? m.Groups[1].Value[0] - '0' : 2;
        }

        /// <summary>The ones with a shop front among the mixed houses.</summary>
        private static readonly string[] MixStores = { "ESKHalo02", "ESKHalo07", "ESKHalo16" };

        private static bool IsStore(string source) => HomeSpecs.Find(source)?.Store ??
            (Array.Exists(MixStores, m => source.StartsWith(m, StringComparison.Ordinal)) || source.IndexOf("Store", StringComparison.OrdinalIgnoreCase) >= 0 || source.IndexOf("tinda", StringComparison.OrdinalIgnoreCase) >= 0);

        private static void Equip(BuildingPrefab p, string source, ZonePrefab zone, bool themed, int households)
        {
            // What only makes sense for the original: menus, unlocking, growing in a zone, being one of a kind, old names.
            p.Remove<UIObject>();
            p.Remove<Unlockable>();
            p.Remove<SpawnableBuilding>();
            p.Remove<SignatureBuilding>();
            p.Remove<UniqueObject>();
            p.Remove<ObsoleteIdentifiers>();
            p.AddOrGetComponent<PlaceableZonedBuilding>().m_ZoneType = zone;

            var placeable = p.AddOrGetComponent<PlaceableObject>();
            placeable.m_ConstructionCost = (uint)(400 * p.m_LotWidth * p.m_LotDepth);
            placeable.m_XPReward = 0;

            var homes = p.AddOrGetComponent<BuildingProperties>();
            int floors = Floors(source);
            homes.m_ResidentialProperties = households > 0 ? households : HomeSpecs.Find(source)?.Households ?? math.max(1, p.m_LotWidth * p.m_LotDepth * (themed ? floors : 1));
            homes.m_SpaceMultiplier = People.SpaceMultiplier(homes.m_ResidentialProperties, p.m_LotWidth * p.m_LotDepth);
            homes.m_AllowedSold = IsStore(source) ? new[] { ResourceInEditor.ConvenienceFood } : Array.Empty<ResourceInEditor>();
            homes.m_AllowedInput = Array.Empty<ResourceInEditor>();
            homes.m_AllowedManufactured = Array.Empty<ResourceInEditor>();
            homes.m_AllowedStored = Array.Empty<ResourceInEditor>();
        }
    }
}
