// Eskinita.dll: a small starter with no reference to Placemaker.
//
// The game loads mods from the local Mods folder before those from Paradox Mods, and gives up for good on a mod whose
// references are not there yet. So the part that needs Placemaker (Eskinita.Main.dll) travels inside this one, and is
// loaded once Placemaker is running, wherever that one comes from.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Colossal.Core;
using Colossal.Logging;
using Game;
using Game.Modding;
using Unity.Entities;

namespace Eskinita.Loader
{
    public sealed class Mod : IMod
    {
        private const string Needed = "Placemaker", Main = "Eskinita.Main";
        private static readonly ILog Log = LogManager.GetLogger("Eskinita").SetShowsErrorsInUI(false);
        private bool _disposed;
        private Action _stop;

        public void OnLoad(UpdateSystem updateSystem)
        {
            Log.Info($"Eskinita {typeof(Mod).Assembly.GetName().Version} is waiting for Placemaker.");
            // Runs on the main thread between frames, so Placemaker has finished its own start when we see it.
            MainThreadDispatcher.RegisterUpdater(() =>
            {
                if (_disposed) return true;
                if (Loaded(Needed) == null) return false;
                try { Start(updateSystem); }
                catch (Exception e) { Log.Error(e, "Eskinita could not start"); }
                return true;
            });
        }

        public void OnDispose()
        {
            _disposed = true;
            _stop?.Invoke();
            _stop = null;
            AppDomain.CurrentDomain.AssemblyResolve -= Resolve;
        }

        private void Start(UpdateSystem updateSystem)
        {
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            var main = Loaded(Main) ?? Assembly.Load(Read(Main + ".dll"));
            TypeManager.InitializeAdditionalTypes(main);   // the game does this for the mods it loads itself
            var entry = main.GetType("Eskinita.Entry", true);
            _stop = (Action)Delegate.CreateDelegate(typeof(Action), entry, "Stop");
            ((Action<UpdateSystem>)Delegate.CreateDelegate(typeof(Action<UpdateSystem>), entry, "Start"))(updateSystem);
        }

        /// <summary>Mods are loaded from memory, where the runtime does not always find one for another by itself.</summary>
        private static Assembly Resolve(object sender, ResolveEventArgs e)
        {
            string name = new AssemblyName(e.Name).Name;
            return name == Needed || name == "0Harmony" ? Loaded(name) : null;
        }

        private static Assembly Loaded(string name) =>
            AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == name).OrderByDescending(a => a.GetName().Version).FirstOrDefault();

        private static byte[] Read(string resource)
        {
            using (var from = typeof(Mod).Assembly.GetManifestResourceStream(resource) ?? throw new FileNotFoundException(resource + " is missing from Eskinita.dll"))
            using (var to = new MemoryStream()) { from.CopyTo(to); return to.ToArray(); }
        }
    }
}
