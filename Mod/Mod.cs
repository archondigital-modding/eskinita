using System;
using Colossal.Logging;
using Game;

namespace Eskinita
{
    internal static class Mod
    {
        public static readonly ILog Log = LogManager.GetLogger(nameof(Eskinita)).SetShowsErrorsInUI(false);
    }

    /// <summary>Called by the starter (Loader/Mod.cs), by name, once Placemaker is loaded.</summary>
    public static class Entry
    {
        public static void Start(UpdateSystem updateSystem)
        {
            Mod.Log.Info($"Eskinita {typeof(Mod).Assembly.GetName().Version} loading");
            // Runtime prefabs must be added before the game initialises new prefabs in the same phase; later ones never
            // get an archetype. Runs in every city, so saves with our homes always find them.
            Try("homes", () => updateSystem.UpdateBefore<Homes.HomePrefabSystem, Game.Prefabs.PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate));
            Try("families", () => updateSystem.UpdateAt<Homes.FamilySystem>(SystemUpdatePhase.GameSimulation));
            Try("hidden shacks", () => updateSystem.UpdateAt<Homes.GhostSystem>(SystemUpdatePhase.GameSimulation));
            Try("texts", Hookup.Texts.Register);
            Try("Placemaker", Hookup.PlacemakerLink.Install);
        }

        public static void Stop()
        {
            Try("Placemaker", Hookup.PlacemakerLink.Remove);
            Try("texts", Hookup.Texts.Unregister);
        }

        private static void Try(string what, Action run)
        {
            try { run(); }
            catch (Exception e) { Mod.Log.Error(e, $"Eskinita: '{what}' failed"); }
        }
    }
}
