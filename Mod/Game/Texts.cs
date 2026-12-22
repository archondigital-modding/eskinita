using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Colossal.Localization;
using Game.SceneFlow;
using Newtonsoft.Json;

namespace Eskinita.Hookup
{
    /// <summary>Panel texts. Embedded in the DLL; every locale gets the English ones until it has its own.</summary>
    internal static class Texts
    {
        private static readonly List<KeyValuePair<string, MemorySource>> Added = new List<KeyValuePair<string, MemorySource>>();

        public static void Register()
        {
            var manager = GameManager.instance?.localizationManager;
            if (manager == null) return;
            Dictionary<string, string> texts;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Eskinita.Lang.en-US.json"))
            using (var r = new StreamReader(s ?? throw new FileNotFoundException("texts are missing from the DLL")))
                texts = JsonConvert.DeserializeObject<Dictionary<string, string>>(r.ReadToEnd());
            foreach (var (id, name, what) in new[] { (Core.NarrowLanes.OneWay, "Eskinita, one-way", "A narrow lane: one car and one person fit."), (Core.NarrowLanes.TwoWay, "Eskinita, shared", "A narrow lane that cars use in turns, for dead ends."),
                (Core.NarrowLanes.TightOneWay, "Eskinita, narrowest one-way", "One car lane and one walking lane, nothing else."), (Core.NarrowLanes.TightTwoWay, "Eskinita, narrowest shared", "One shared car lane and one walking lane, for dead ends.") })
            {
                texts[$"Assets.NAME[{id}]"] = name;
                texts[$"Assets.DESCRIPTION[{id}]"] = what;
            }
            foreach (var locale in manager.GetSupportedLocales())
            {
                var source = new MemorySource(texts);
                manager.AddSource(locale, source);
                Added.Add(new KeyValuePair<string, MemorySource>(locale, source));
            }
        }

        /// <summary>Names of the homes and shacks, once it is known which there are.</summary>
        public static void Names(Dictionary<string, string> names)
        {
            var manager = GameManager.instance?.localizationManager;
            var texts = new Dictionary<string, string>();
            foreach (var n in names) if (Named.Add(n.Key)) texts[$"Assets.NAME[{n.Key}]"] = n.Value;
            if (manager == null || texts.Count == 0) return;
            foreach (var locale in manager.GetSupportedLocales())
            {
                var source = new MemorySource(texts);
                manager.AddSource(locale, source);
                Added.Add(new KeyValuePair<string, MemorySource>(locale, source));
            }
        }

        private static readonly HashSet<string> Named = new HashSet<string>(StringComparer.Ordinal);

        public static void Unregister()
        {
            var manager = GameManager.instance?.localizationManager;
            if (manager != null) foreach (var a in Added) manager.RemoveSource(a.Key, a.Value);
            Added.Clear();
            Named.Clear();
        }
    }
}
