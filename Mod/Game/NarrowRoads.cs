// Eskinita: builds the narrow roads from the base game's one-way alley: its car lane, one of its walking strips, its edges.
//
// Then the same four as "tight": only the car strip and the walking strip. The bare tight ones are trimmed too, which is
// safe because nothing is drawn; a visible strip keeps its width, since its mesh would not shrink with it.
//
// Four prefabs: one-way and two-way (one shared lane, for dead ends), each also "bare": the same road with every mesh layer
// hidden (NetSectionInfo.m_HiddenLayers), so the ground, surfaces and decals show through while cars, people, pipes and
// cables work as on any road. The visible two also appear in the game's road menu next to the alley.
using System;
using System.Collections.Generic;
using Eskinita.Core;
using Game.Net;
using Game.Prefabs;
using Unity.Mathematics;

namespace Eskinita.Homes
{
    internal static class NarrowRoads
    {
        private const NetPieceLayerMask AllLayers = NetPieceLayerMask.Surface | NetPieceLayerMask.Bottom | NetPieceLayerMask.Top | NetPieceLayerMask.Side;
        private static bool _tried;

        /// <summary>Once, as soon as the base roads are loaded. A failure leaves the 8 m lanes as the only choice.</summary>
        public static void Ensure(PrefabSystem prefabs)
        {
            if (_tried || !(Get<RoadPrefab>(prefabs, "Alley Oneway") is RoadPrefab alley)) return;
            _tried = true;
            try
            {
                if (alley.m_Sections == null || alley.m_Sections.Length == 0) throw new InvalidOperationException("the alley has no sections");
                var kept = Pick(alley.m_Sections, out int car);
                if (car < 0) throw new InvalidOperationException("no car lane found in the alley");
                float width = 0f;
                foreach (var s in kept) width += Width(s.m_Section);
                if (width < 3f || width >= 7.9f) throw new InvalidOperationException($"unexpected width {width:0.0} m");
                var zone = alley.m_ZoneBlock ?? Get<RoadPrefab>(prefabs, "Alley")?.m_ZoneBlock ?? Get<RoadPrefab>(prefabs, "Small Road")?.m_ZoneBlock;
                // Without zone blocks the game gives a road no service coverage, and the homes along it none either.
                if (zone == null) throw new InvalidOperationException("no zone block found");

                var both = Copy(kept);
                both[car].m_Section = Variant(prefabs, kept[car].m_Section, true);
                kept[car].m_Section = Variant(prefabs, kept[car].m_Section, false);
                Add(prefabs, alley, NarrowLanes.OneWay, kept, zone, false);
                Add(prefabs, alley, NarrowLanes.TwoWay, both, zone, false);
                Add(prefabs, alley, NarrowLanes.OneWayBare, kept, zone, true);
                Add(prefabs, alley, NarrowLanes.TwoWayBare, both, zone, true);
                var lanes = new NarrowLanes { Width = width };
                try { Tight(prefabs, alley, kept, both, zone, car, lanes); }
                catch (Exception e) { Mod.Log.Warn("Eskinita: the narrowest lanes are not available, narrow ones are used: " + e.Message); }
                try { Footpath(prefabs, lanes); }
                catch (Exception e) { Mod.Log.Warn("Eskinita: the narrow footpath is not available, the game's path is used: " + e.Message); }
                LanePool.Publish(lanes);
                Mod.Log.Info($"Eskinita: narrow roads ready, {width:0.0} m wide ({kept.Length} of {alley.m_Sections.Length} alley sections).");
            }
            catch (Exception e) { Mod.Log.Warn("Eskinita: narrow roads are not available, 8 m lanes are used: " + e.Message); }
        }

        /// <summary>Metres: a fire engine is about 2.5 m wide.</summary>
        private const float CarStrip = 2.8f, WalkStrip = 1.2f;

        private static void Tight(PrefabSystem prefabs, RoadPrefab alley, NetSectionInfo[] one, NetSectionInfo[] both, ZoneBlockPrefab zone, int car, NarrowLanes lanes)
        {
            // Pieces that hold no lane of any kind are trim. Pipes and cables are lanes too, so what carries them stays.
            NetSectionInfo[] Bones(NetSectionInfo[] from, bool trim)
            {
                var r = new List<NetSectionInfo>();
                for (int i = 0; i < from.Length; i++)
                {
                    float w = Width(from[i].m_Section);
                    if (i != car && w > 0.01f && !HasLanes(from[i].m_Section)) continue;
                    var s = Copy(new[] { from[i] })[0];
                    if (trim && w > 0.01f) s.m_Section = Trim(prefabs, s.m_Section, i == car ? CarStrip : Has(s.m_Section, false) ? WalkStrip : 0.1f);
                    r.Add(s);
                }
                return r.ToArray();
            }
            float Sum(NetSectionInfo[] a) { float w = 0f; foreach (var s in a) w += Width(s.m_Section); return w; }
            var seen = Bones(one, false); var bare = Bones(one, true);
            float wide = Sum(seen), thin = Sum(bare);
            if (thin < 3f || thin > wide + 0.01f) throw new InvalidOperationException($"unexpected width {thin:0.0} m");
            Add(prefabs, alley, NarrowLanes.Name(true, true, false), seen, zone, false);
            Add(prefabs, alley, NarrowLanes.Name(true, false, false), Bones(both, false), zone, false);
            Add(prefabs, alley, NarrowLanes.Name(true, true, true), bare, zone, true);
            Add(prefabs, alley, NarrowLanes.Name(true, false, true), Bones(both, true), zone, true);
            lanes.TightWidth = wide; lanes.TightBareWidth = thin;
            Mod.Log.Info($"Eskinita: narrowest lanes ready, {thin:0.0} m wide ({wide:0.0} m when visible).");
        }

        /// <summary>Real alleys are 1.5 to 2 m wide; the game's paths are about 3.</summary>
        private const float Alley = 1.6f;

        private static void Footpath(PrefabSystem prefabs, NarrowLanes lanes)
        {
            if (!(Get<PathwayPrefab>(prefabs, "Pavement Path") is PathwayPrefab path) || path.m_Sections == null) throw new InvalidOperationException("no path to start from");
            var sections = Copy(path.m_Sections);
            float width = 0f, thin = 0f;
            foreach (var s in sections) width += Width(s.m_Section);
            if (width <= Alley) throw new InvalidOperationException($"unexpected width {width:0.0} m");
            foreach (var s in sections)
            {
                float w = Width(s.m_Section);
                if (w > 0.01f) s.m_Section = Trim(prefabs, s.m_Section, w * Alley / width);
                thin += Width(s.m_Section);
                s.m_HiddenLayers = AllLayers;
            }
            var p = (PathwayPrefab)path.Clone(NarrowLanes.Footpath);
            p.m_Sections = sections;
            p.Remove<Unlockable>(); p.Remove<NetSubObjects>(); p.Remove<UIObject>();
            Add(prefabs, p);
            lanes.FootpathWidth = thin;
            Mod.Log.Info($"Eskinita: narrow footpath ready, {thin:0.0} m wide.");
        }

        private static bool HasLanes(NetSectionPrefab section)
        {
            foreach (var p in Pieces(section)) if (p.TryGet<NetPieceLanes>(out var l) && l.m_Lanes != null && l.m_Lanes.Length > 0) return true;
            return false;
        }

        /// <summary>A copy of a section no wider than given; its lanes move in with it.</summary>
        private static NetSectionPrefab Trim(PrefabSystem prefabs, NetSectionPrefab section, float width)
        {
            if (Width(section) <= width + 0.01f) return section;
            string name = section.name + " Tight " + width.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            if (Get<NetSectionPrefab>(prefabs, name) is NetSectionPrefab had) return had;
            var copy = (NetSectionPrefab)section.Clone(name);
            for (int i = 0; copy.m_Pieces != null && i < copy.m_Pieces.Length; i++)
            {
                var info = copy.m_Pieces[i];
                if (info?.m_Piece == null || info.m_Piece.m_Width <= width) continue;
                float k = width / info.m_Piece.m_Width;
                var p = (NetPiecePrefab)info.m_Piece.Clone(name + " " + info.m_Piece.name + " " + i);
                p.m_Width = width;
                if (p.TryGet<NetPieceLanes>(out var lanes) && lanes.m_Lanes != null) foreach (var l in lanes.m_Lanes) if (l != null) l.m_Position.x *= k;
                info.m_Offset.x *= k;
                Add(prefabs, p);
                info.m_Piece = p;
            }
            for (int i = 0; copy.m_SubSections != null && i < copy.m_SubSections.Length; i++)
                if (copy.m_SubSections[i]?.m_Section != null) copy.m_SubSections[i].m_Section = Trim(prefabs, copy.m_SubSections[i].m_Section, width);
            Add(prefabs, copy);
            return copy;
        }

        private static T Get<T>(PrefabSystem prefabs, string name) where T : PrefabBase =>
            prefabs.TryGetPrefab(new PrefabID(typeof(T).Name, name), out var p) ? p as T : null;

        private static bool Conditional(NetPieceRequirements[] r) => r != null && r.Length > 0;

        /// <summary>The first car lane, the walking strip nearest to it, and the thin edge pieces, in their order.</summary>
        private static NetSectionInfo[] Pick(NetSectionInfo[] all, out int car)
        {
            int lane = -1, walk = -1;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i]?.m_Section == null || Conditional(all[i].m_RequireAll) || Conditional(all[i].m_RequireAny)) continue;
                if (lane < 0 && Has(all[i].m_Section, true)) lane = i;
            }
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i]?.m_Section == null || i == lane || Conditional(all[i].m_RequireAll) || Conditional(all[i].m_RequireAny)) continue;
                if (!Has(all[i].m_Section, true) && Has(all[i].m_Section, false) && (walk < 0 || math.abs(i - lane) <= math.abs(walk - lane))) walk = i;
            }
            var kept = new List<NetSectionInfo>();
            car = -1;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i]?.m_Section == null) continue;
                bool edge = Width(all[i].m_Section) <= 0.6f && !Has(all[i].m_Section, true) && !Has(all[i].m_Section, false);
                if (i != lane && i != walk && !edge) continue;
                if (i == lane) car = kept.Count;
                kept.Add(all[i]);
            }
            return Copy(kept.ToArray());
        }

        private static NetSectionInfo[] Copy(NetSectionInfo[] from) => Array.ConvertAll(from, s => new NetSectionInfo
        {
            m_Section = s.m_Section, m_RequireAll = s.m_RequireAll ?? Array.Empty<NetPieceRequirements>(), m_RequireAny = s.m_RequireAny ?? Array.Empty<NetPieceRequirements>(),
            m_RequireNone = s.m_RequireNone ?? Array.Empty<NetPieceRequirements>(), m_HiddenLayers = s.m_HiddenLayers, m_Invert = s.m_Invert, m_Flip = s.m_Flip, m_Median = s.m_Median, m_HalfLength = s.m_HalfLength, m_Offset = s.m_Offset,
        });

        private static IEnumerable<NetPiecePrefab> Pieces(NetSectionPrefab section)
        {
            if (section?.m_Pieces != null) foreach (var p in section.m_Pieces) if (p?.m_Piece != null) yield return p.m_Piece;
            if (section?.m_SubSections != null)
                foreach (var s in section.m_SubSections)
                    if (s?.m_Section != null && s.m_Section != section) foreach (var p in Pieces(s.m_Section)) yield return p;
        }

        private static float Width(NetSectionPrefab section)
        {
            float w = 0f;
            foreach (var p in Pieces(section)) if (p.m_Layer == NetPieceLayer.Surface) w = math.max(w, p.m_Width);
            return w;
        }

        private static bool Has(NetSectionPrefab section, bool cars)
        {
            foreach (var p in Pieces(section))
                if (p.TryGet<NetPieceLanes>(out var lanes) && lanes.m_Lanes != null)
                    foreach (var l in lanes.m_Lanes)
                        if (l?.m_Lane != null && (cars ? IsCar(l.m_Lane) : l.m_Lane.Has<Game.Prefabs.PedestrianLane>())) return true;
            return false;
        }

        private static bool IsCar(NetLanePrefab lane) => lane.TryGet<Game.Prefabs.CarLane>(out var c) && (c.m_RoadType & RoadTypes.Car) != 0;

        /// <summary>
        /// How much a driver dislikes each metre, on top of the travel time: the strength of the game's own "no through traffic"
        /// district policy (1 behaviour per metre, PathfindJobs.CalculateCost), plus some discomfort.
        /// Fire engines, ambulances and police on a call weigh time only (weights 1,0,0,0 in their dispatch and AI systems), so
        /// it costs them nothing. People who live here still drive in: it is a price, not a ban. Service coverage is worked out
        /// from length alone and does not change.
        /// </summary>
        private const float Behaviour = 1f, Discomfort = 0.3f;

        private static PathfindPrefab Hassle(PrefabSystem prefabs, PathfindPrefab normal)
        {
            string name = "Eskinita " + normal.name;
            if (prefabs.TryGetPrefab(new PrefabID(normal.GetType().Name, name), out var had) && had is PathfindPrefab known) return known;
            var p = (PathfindPrefab)normal.Clone(name);
            if (!p.TryGet<CarPathfind>(out var car)) throw new InvalidOperationException("the alley's lane has no car costs");
            var c = car.m_DrivingCost;
            c.m_Behaviour += Behaviour;
            c.m_Comfort += Discomfort;
            car.m_DrivingCost = c;
            Add(prefabs, p);
            return p;
        }

        /// <summary>The same section with its car lane made a hassle for through traffic and, for dead ends, open both ways.</summary>
        private static NetSectionPrefab Variant(PrefabSystem prefabs, NetSectionPrefab section, bool twoWay)
        {
            string tag = twoWay ? " Two-Way" : " One-Way", name = "Eskinita " + section.name + tag;
            if (Get<NetSectionPrefab>(prefabs, name) is NetSectionPrefab had) return had;
            var copy = (NetSectionPrefab)section.Clone(name);
            bool done = false;
            for (int i = 0; copy.m_Pieces != null && i < copy.m_Pieces.Length; i++)
            {
                var piece = copy.m_Pieces[i].m_Piece;
                if (piece == null || !piece.TryGet<NetPieceLanes>(out var lanes) || lanes.m_Lanes == null || !Array.Exists(lanes.m_Lanes, l => l?.m_Lane != null && IsCar(l.m_Lane))) continue;
                var p = (NetPiecePrefab)piece.Clone("Eskinita " + piece.name + tag + " " + i);
                p.TryGet(out lanes);
                foreach (var l in lanes.m_Lanes)
                {
                    if (l?.m_Lane == null || !IsCar(l.m_Lane)) continue;
                    string laneName = "Eskinita " + l.m_Lane.name + tag;
                    if (!(prefabs.TryGetPrefab(new PrefabID(l.m_Lane.GetType().Name, laneName), out var known) && known is NetLanePrefab lane))
                    {
                        lane = (NetLanePrefab)l.m_Lane.Clone(laneName);
                        lane.TryGet<Game.Prefabs.CarLane>(out var c);
                        if (twoWay) { c.m_Twoway = true; c.m_StartingLane = c.m_EndingLane = false; }
                        if (lane.m_PathfindPrefab == null) throw new InvalidOperationException("the alley's lane has no pathfinding");
                        lane.m_PathfindPrefab = Hassle(prefabs, lane.m_PathfindPrefab);
                        Add(prefabs, lane);
                    }
                    l.m_Lane = lane;
                }
                Add(prefabs, p);
                copy.m_Pieces[i].m_Piece = p;
                done = true;
            }
            if (!done) throw new InvalidOperationException("no car lane found in the alley's section");
            Add(prefabs, copy);
            return copy;
        }

        private static void Add(PrefabSystem prefabs, PrefabBase p)
        {
            p.Remove<ObsoleteIdentifiers>();
            if (!prefabs.AddPrefab(p)) throw new InvalidOperationException("the game refused '" + p.name + "'");
        }

        private static void Add(PrefabSystem prefabs, RoadPrefab alley, string name, NetSectionInfo[] sections, ZoneBlockPrefab zone, bool bare)
        {
            if (Get<RoadPrefab>(prefabs, name) != null) return;
            var road = (RoadPrefab)alley.Clone(name);
            road.m_Sections = Copy(sections);
            road.m_ZoneBlock = zone;
            road.m_SpeedLimit = 20f;
            road.m_TrafficLights = false;
            road.Remove<Unlockable>();
            if (bare)
            {
                foreach (var s in road.m_Sections) s.m_HiddenLayers = AllLayers;
                road.Remove<NetSubObjects>();
                road.Remove<UIObject>();
            }
            Add(prefabs, road);
        }
    }
}
