// Eskinita: families as large as real ones. The game makes households of one to about five people for the whole city; it has no way to ask for
// others in some buildings. So once a household has moved into one of our homes, its missing relatives are added, the way the
// game adds a newborn: a citizen entity with its household and the building it is in. The game's own systems do the rest.
//
// Nothing extra is stored in the save. After loading, families of three or more count as complete. Smaller ones get the size that
// belongs to their first member, which is the same as before: they are finished if they were not, and else left alone.
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Eskinita.Core;
using Game;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.Scripting;
using Random = Unity.Mathematics.Random;

namespace Eskinita.Homes
{
    public sealed partial class FamilySystem : GameSystemBase
    {
        /// <summary>At most so many new people at a time: a settlement that fills up at once must not stall the game.</summary>
        private const int MostAtOnce = 150;

        private PrefabSystem _prefabs;
        private EndFrameBarrier _barrier;
        private EntityQuery _households, _people, _buildings;
        private int _passes;
        private HashSet<Entity> _complete = new HashSet<Entity>(), _seen = new HashSet<Entity>();
        private readonly Dictionary<Entity, bool> _ours = new Dictionary<Entity, bool>();
        private bool _justLoaded = true;
        private Random _random = new Random(0x5E51u);

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 512;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            _households = GetEntityQuery(ComponentType.ReadOnly<Household>(), ComponentType.ReadOnly<HouseholdCitizen>(), ComponentType.ReadOnly<PropertyRenter>(),
                ComponentType.Exclude<TouristHousehold>(), ComponentType.Exclude<CommuterHousehold>(), ComponentType.Exclude<HomelessHousehold>(), ComponentType.Exclude<MovingAway>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            _people = GetEntityQuery(ComponentType.ReadOnly<CitizenData>(), ComponentType.ReadOnly<ArchetypeData>());
            _buildings = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<ResidentialProperty>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Renter>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            RequireForUpdate(_households);
            RequireForUpdate(_people);
        }

        protected override void OnGameLoaded(Context context)
        {
            base.OnGameLoaded(context);
            _complete.Clear(); _seen.Clear(); _ours.Clear(); _justLoaded = true; _passes = 0;
            _random = new Random((uint)System.Environment.TickCount | 1u);
        }

        [Preserve]
        protected override void OnUpdate()
        {
            int added = 0; _seen.Clear();
            using (var kinds = _people.ToEntityArray(Allocator.Temp))
            using (var bodies = _people.ToComponentDataArray<ArchetypeData>(Allocator.Temp))
            using (var all = _households.ToEntityArray(Allocator.Temp))
            using (var households = _households.ToComponentDataArray<Household>(Allocator.Temp))
            using (var homes = _households.ToComponentDataArray<PropertyRenter>(Allocator.Temp))
            {
                EntityCommandBuffer buffer = default; bool open = false;
                for (int i = 0; i < all.Length; i++)
                {
                    var home = homes[i].m_Property;
                    if ((households[i].m_Flags & HouseholdFlags.MovedIn) == 0 || !IsOurs(home)) continue;
                    if (_complete.Contains(all[i])) { _seen.Add(all[i]); continue; }
                    var members = EntityManager.GetBuffer<HouseholdCitizen>(all[i], true);
                    int now = members.Length;
                    if (now == 0 || !EntityManager.HasComponent<Citizen>(members[0].m_Citizen)) continue;
                    ushort first = EntityManager.GetComponentData<Citizen>(members[0].m_Citizen).m_PseudoRandom;
                    if (_justLoaded && now >= People.Settled) { _seen.Add(all[i]); continue; }
                    if (added >= MostAtOnce) continue;   // their turn comes
                    if (!open) { buffer = _barrier.CreateCommandBuffer(); open = true; }
                    for (int more = People.FamilySize(first) - now; more > 0; more--, added++)
                    {
                        int k = _random.NextInt(kinds.Length);
                        var person = buffer.CreateEntity(bodies[k].m_Archetype);
                        buffer.SetComponent(person, new PrefabRef { m_Prefab = kinds[k] });
                        buffer.AddComponent(person, new HouseholdMember { m_Household = all[i] });
                        buffer.SetComponent(person, new Citizen { m_BirthDay = People.Relative(_random.NextFloat()), m_State = CitizenFlags.None });
                        buffer.AddComponent(person, new CurrentBuilding { m_CurrentBuilding = home });
                    }
                    _seen.Add(all[i]);
                }
            }
            (_complete, _seen) = (_seen, _complete);
            _justLoaded = false;
            Homes(_passes++ % 128 == 2);
        }

        /// <summary>
        /// Puts homes with free places back on the market: the game does that by itself for buildings that grew in a zone, but not
        /// always for placed ones, and a settlement would slowly empty. Now and then also writes to the log how full it is.
        /// </summary>
        private void Homes(bool report)
        {
            int buildings = 0, places = 0, taken = 0, people = 0, listed = 0;
            EntityCommandBuffer buffer = default;
            using (var all = _buildings.ToEntityArray(Allocator.Temp))
                foreach (var b in all)
                {
                    if (!IsOurs(b)) continue;
                    var prefab = EntityManager.GetComponentData<PrefabRef>(b).m_Prefab;
                    if (!EntityManager.HasComponent<BuildingPropertyData>(prefab)) continue;
                    int room = EntityManager.GetComponentData<BuildingPropertyData>(prefab).m_ResidentialProperties, here = 0;
                    var renters = EntityManager.GetBuffer<Renter>(b, true);
                    for (int i = 0; i < renters.Length; i++)
                        if (EntityManager.HasBuffer<HouseholdCitizen>(renters[i].m_Renter)) { here++; people += EntityManager.GetBuffer<HouseholdCitizen>(renters[i].m_Renter, true).Length; }
                    buildings++; places += room; taken += here;
                    if (here >= room || EntityManager.HasComponent<PropertyOnMarket>(b) || EntityManager.HasComponent<PropertyToBeOnMarket>(b) || EntityManager.HasComponent<Destroyed>(b)) continue;
                    if (listed++ == 0) buffer = _barrier.CreateCommandBuffer();
                    buffer.AddComponent<PropertyToBeOnMarket>(b);
                }
            if (listed > 0) Mod.Log.Info($"Eskinita: {listed} groups of homes with free places are on the market again.");
            if (report && buildings > 0) Mod.Log.Info($"Eskinita: {taken} households with {people} people in {buildings} groups of homes, room for {places} households.");
        }

        private bool IsOurs(Entity home)
        {
            if (!EntityManager.HasComponent<PrefabRef>(home) || EntityManager.HasComponent<Abandoned>(home)) return false;
            var prefab = EntityManager.GetComponentData<PrefabRef>(home).m_Prefab;
            if (_ours.TryGetValue(prefab, out bool ours)) return ours;
            ours = _prefabs.TryGetPrefab<PrefabBase>(prefab, out var p) && p != null && p.name.StartsWith(HomePrefabSystem.CopyPrefix, System.StringComparison.Ordinal);
            return _ours[prefab] = ours;
        }
    }
}
