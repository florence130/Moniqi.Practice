using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Moniqi.PracticeAct
{
    // The ACT game reader still observes 104 (combat start) in a local exercise.
    // The Utils check assumes a real saved party. ZoneBlocked is per-zone runtime
    // state, ignored by XML serialization. Never change Enabled or the party store.
    internal sealed class PracticePartyNotice : IDisposable
    {
        private static readonly Guid Check = new Guid("09ae4800-5ac2-4adf-95cf-210878847e65");
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly List<(object Rule, PropertyInfo Flag, object Plugin)> owned = new List<(object, PropertyInfo, object)>();
        private DateTime retry;
        private uint zone;

        internal bool Observe(uint practiceZone)
        {
            if (practiceZone != zone) { Dispose(); zone = practiceZone; }
            if (zone == 0 || DateTime.UtcNow < retry) return owned.Count != 0;
            retry = DateTime.UtcNow.AddMilliseconds(500);
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
                    a.GetName().Name == "TriggernometryPlugin");
                var plugin = assembly?.GetType("Triggernometry.Core.RealPlugin");
                var bridge = assembly?.GetType("Triggernometry.PluginBridges.BridgeFFXIV");
                var reported = bridge?.GetField("ZoneID", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
                if (reported == null || Convert.ToUInt32(reported) != zone)
                {
                    Restore();
                    return false;
                }
                var running = plugin?.GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                if (running == null || plugin.GetField("ActiveTextTriggers", Instance)?.GetValue(running) is not IEnumerable active ||
                    !Monitor.TryEnter(active)) return false;
                try
                {
                    foreach (var rule in active)
                    {
                        var type = rule.GetType();
                        if (type.FullName != "Triggernometry.Core.Trigger" ||
                            !Equals(type.GetProperty("Id")?.GetValue(rule), Check) ||
                            !Equals(type.GetProperty("Name")?.GetValue(rule), "检查配置 / 小队")) continue;
                        var flag = type.GetProperty("ZoneBlocked");
                        if (flag?.CanWrite != true || flag.GetValue(rule) is not false) continue;
                        flag.SetValue(rule, true);
                        if (!owned.Any(entry => ReferenceEquals(entry.Rule, rule))) owned.Add((rule, flag, running));
                    }
                }
                finally { Monitor.Exit(active); }
                return owned.Count != 0;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Restore();
                retry = DateTime.UtcNow.AddSeconds(3);
                return false;
            }
        }

        private void Restore()
        {
            foreach (var (rule, flag, plugin) in owned)
            {
                try
                {
                    if (flag.GetValue(rule) is not true) continue;
                    // A real zone change may already have set this flag again
                    // for the new zone. Respect the same filter as ZoneChanged.
                    bool allowed = true;
                    try
                    {
                        if (plugin.GetType().GetField("currentZone", Instance)?.GetValue(plugin) is string current)
                            allowed = rule.GetType().GetMethod("PassesZoneRestriction", Instance, null,
                                new[] { typeof(string) }, null)?.Invoke(rule, new object[] { current }) is not false;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { }
                    if (allowed) flag.SetValue(rule, false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
            owned.Clear();
        }

        public void Dispose()
        {
            Restore();
            zone = 0;
            retry = default;
        }
    }
}
