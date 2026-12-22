// Eskinita: attaches to an unmodified Placemaker.
//  * Placemaker looks for types in its own DLL only, so ours is added to its list.
//  * Its catalog refuses buildings as props (KindMatches); one Harmony postfix allows them for our category and nothing else.
//  * Its tidy-up (Declutter) nudges or drops props that come within 5 cm of a road. Our planner has already fitted homes, shacks
//    and kerbs to the lanes, and a nudge of up to 2 m opens gaps, so they are left out of it. Everything else still takes part.
using System;
using System.Collections.Generic;
using System.Reflection;
using Eskinita.Core;
using HarmonyLib;
using Placemaker.Core;
using Placemaker.Core.Build;
using Unity.Entities;

namespace Eskinita.Hookup
{
    internal static class PlacemakerLink
    {
        private const string HarmonyId = "archondigital.eskinita";
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

        public static void Install()
        {
            var target = AccessTools.Method(typeof(Placemaker.Game.Assets.AssetCatalogSystem), "KindMatches", new[] { typeof(Entity), typeof(string) });
            if (target == null) throw new MissingMethodException("Placemaker changed: AssetCatalogSystem.KindMatches is gone. Eskinita needs an update.");
            var harmony = new Harmony(HarmonyId);
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(PlacemakerLink), nameof(AllowHomes)));
            KeepInPlace(harmony);

            var all = new List<IAreaGenerator>(GeneratorRegistry.All);   // builds Placemaker's own list first
            if (!all.Exists(g => g.Id == EskinitaLayer.LayerId))
            {
                all.Add(new EskinitaLayer());
                all.Sort((a, b) => Order(a).CompareTo(Order(b)));
                Set("_all", all);
                Set("_loose", null);   // rebuilt on the next question
            }
            if (GeneratorRegistry.Get(EskinitaLayer.LayerId) == null || !GeneratorRegistry.IsLoose(EskinitaLayer.LayerId))
                throw new InvalidOperationException("Placemaker did not accept the new type.");
            Mod.Log.Info("Eskinita: 'Informal settlement' added to Placemaker.");
        }

        /// <summary>Only an improvement: without it settlements still work, with some houses a little out of line.</summary>
        private static void KeepInPlace(Harmony harmony)
        {
            var pass = AccessTools.Method(typeof(Declutter), "RunInner");
            var size = AccessTools.Method(typeof(Declutter), nameof(Declutter.TryFootprint), new[] { typeof(PlannedObject), typeof(IReadOnlyDictionary<string, AssetInfo>), typeof(Declutter.Footprint).MakeByRefType() });
            if (pass == null || size == null) { Mod.Log.Warn("Eskinita: Placemaker's tidy-up has changed, so it may move or remove some shacks."); return; }
            harmony.Patch(size, postfix: new HarmonyMethod(typeof(PlacemakerLink), nameof(SkipOurs)));
            harmony.Patch(pass, prefix: new HarmonyMethod(typeof(PlacemakerLink), nameof(TidyStarts)), finalizer: new HarmonyMethod(typeof(PlacemakerLink), nameof(TidyEnds)));
        }

        /// <summary>Plans are made on worker threads: each knows only of its own pass. Other users of TryFootprint are not affected.</summary>
        [ThreadStatic] private static bool _tidying;
        private static void TidyStarts() => _tidying = true;
        private static void TidyEnds() => _tidying = false;

        private static void SkipOurs(PlannedObject o, ref bool __result)
        {
            if (_tidying && __result && (o.Category == HomePool.Category || o.Category == HomePool.InfillCategory)) __result = false;
        }

        public static void Remove() => new Harmony(HarmonyId).UnpatchAll(HarmonyId);

        private static int Order(IAreaGenerator g) =>
            ((AreaGeneratorAttribute)Attribute.GetCustomAttribute(g.GetType(), typeof(AreaGeneratorAttribute)))?.Order ?? int.MaxValue;

        private static void Set(string field, object value)
        {
            var f = typeof(GeneratorRegistry).GetField(field, Hidden) ?? throw new MissingFieldException("GeneratorRegistry", field);
            f.SetValue(null, value);
        }

        private static void AllowHomes(ComponentSystemBase __instance, Entity e, string category, ref bool __result)
        {
            if (!__result && category == HomePool.Category) __result = __instance.EntityManager.HasComponent<Game.Prefabs.BuildingData>(e);
        }
    }
}
