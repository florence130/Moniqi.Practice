// Only loaded in the isolated portable test. No saved rules or characters are read.
using System;
using System.Collections.Generic;

namespace Triggernometry.PluginBridges
{
    public static class BridgeFFXIV { public static uint ZoneID; }
}

namespace Triggernometry.Core
{
    public sealed class Trigger
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public bool ZoneBlocked { get; set; }
        internal bool PassesZoneRestriction(string zone) { return zone != "Filtered"; }
    }

    public sealed class RealPlugin
    {
        private static readonly RealPlugin _instance = new RealPlugin();
        internal readonly List<Trigger> ActiveTextTriggers = new List<Trigger>();
        internal string currentZone = "Practice";
        public static void ChangeZone(string name) { _instance.currentZone = name; }
        public static void Add(params Trigger[] rules) { _instance.ActiveTextTriggers.AddRange(rules); }
    }
}
