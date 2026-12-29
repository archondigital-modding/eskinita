// Eskinita: shacks the game has hidden do not come back.
//
// The game never removes a prop that overlaps something else: it hides it (Game.Common.Overridden), and shows it again once the
// other thing is gone. That is how trees return when a road is taken away. In a settlement as tight as ours many scenery shacks
// overlap a neighbour or a lane, and have been hidden since the day they were made. The bulldozer cannot hit what is hidden. So
// when the visible houses were cleared for a road, the hidden ones turned up in their place a little later.
//
// Here our own scenery (shacks and kerbs, never homes) is removed for good once it has stayed hidden for a few seconds. Nothing
// that could be seen changes. While something is being placed, what it covers is only hidden for the moment, so nothing is counted then.
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.Scripting;

namespace Eskinita.Homes
{
    public sealed partial class GhostSystem : GameSystemBase
    {
        /// <summary>Names of our scenery prefabs; set by HomePrefabSystem whenever it has made them.</summary>
        internal static HashSet<string> Scenery = new HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>Looks in on the city this often (frames of the simulation), and removes what was hidden on so many looks in a row.</summary>
        private const int Every = 64, Looks = 4;
        /// <summary>At most so many at a time: an old city has thousands of them the first time.</summary>
        private const int MostAtOnce = 1500;

        private PrefabSystem _prefabs;
        private ToolSystem _tools;
        private DefaultToolSystem _plain;
        private EndFrameBarrier _barrier;
        private EntityQuery _hidden;
        private int _look, _total;
        private readonly Dictionary<Entity, int> _since = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, bool> _ours = new Dictionary<Entity, bool>();
        private readonly HashSet<Entity> _now = new HashSet<Entity>();
        private readonly List<Entity> _gone = new List<Entity>();

        public override int GetUpdateInterval(SystemUpdatePhase phase) => Every;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _tools = World.GetOrCreateSystemManaged<ToolSystem>();
            _plain = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            _barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            _hidden = GetEntityQuery(ComponentType.ReadOnly<Game.Objects.Static>(), ComponentType.ReadOnly<Overridden>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Owner>(), ComponentType.Exclude<Game.Buildings.Building>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            RequireForUpdate(_hidden);
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _since.Clear(); _ours.Clear(); _total = 0;   // entities of the city before mean nothing in the next
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (Scenery.Count == 0) return;
            if (_tools.activeTool != _plain) { _since.Clear(); return; }
            _look++; _now.Clear(); int removed = 0;
            var buffer = default(EntityCommandBuffer); bool open = false;
            using (var all = _hidden.ToEntityArray(Allocator.Temp))
                foreach (var e in all)
                {
                    var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!_ours.TryGetValue(prefab, out bool ours))
                        _ours[prefab] = ours = _prefabs.TryGetPrefab<PrefabBase>(prefab, out var p) && p != null && Scenery.Contains(p.name);
                    if (!ours) continue;
                    _now.Add(e);
                    if (!_since.TryGetValue(e, out int first)) { _since[e] = _look; continue; }
                    if (_look - first < Looks - 1 || removed >= MostAtOnce) continue;
                    if (!open) { buffer = _barrier.CreateCommandBuffer(); open = true; }
                    buffer.AddComponent<Deleted>(e); removed++;
                }
            _gone.Clear();
            foreach (var known in _since.Keys) if (!_now.Contains(known)) _gone.Add(known);   // shown again, or gone
            foreach (var g in _gone) _since.Remove(g);
            if (removed > 0)
            {
                _total += removed;
                Mod.Log.Info($"Eskinita: {removed} hidden shacks and kerbs removed, so they cannot come back where the land was cleared ({_total} in this city so far).");
            }
        }
    }
}
