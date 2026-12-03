using System.Globalization;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrHyperdimensionalReleaseTests
{
    [TestCase(false)] [TestCase(true)]
    public void EachInstantCuePreparesAndReleasesItsSingleIncomingOwnerAtTheOriginalCueClock(bool owned)
    {
        using var f = new Fixture(owned); f.Advance(53);
        var cues = f.Scenario.Encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId is 25303 or 25582).ToArray();
        var packets = f.Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] is "25303" or "25582").ToArray();
        Assert.That(packets, Has.Length.EqualTo(10));
        Assert.That(f.Resolver.Steps, Has.Count.EqualTo(20));
        for (var i = 0; i < cues.Length; ++i)
        {
            Assert.That(f.Resolver.Steps[i * 2].Step, Is.EqualTo("prepare"));
            Assert.That(f.Resolver.Steps[i * 2 + 1].Step, Is.EqualTo("release"));
            Assert.That(f.Resolver.Steps[i * 2].At, Is.EqualTo(cues[i].At).Within(.001f));
            Assert.That(f.Resolver.Steps[i * 2 + 1].At, Is.EqualTo(cues[i].At).Within(.001f));
            Assert.That(float.Parse(packets[i]["t"], CultureInfo.InvariantCulture), Is.EqualTo(cues[i].At).Within(.001f));
            Assert.That(packets[i]["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(
                cues[i].ResolvedHitSlots.Select(slot => f.Game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
        Assert.That(f.Fake.Timeline.Rows.Any(row => row["kind"] == "cast" && row["id"] is "25303" or "25582"), Is.False);
    }

    [Test]
    public void BothOriginal234HeadmarkerPacketsPrecedeTheirWaveAndTheFirstMarkersPrecedeTheVisualCast()
    {
        using var f = new Fixture(false); f.Advance(53);
        var rows = f.Fake.Timeline.Rows;
        var markers = rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x22" && row["p"].StartsWith("0xEA,")).ToArray();
        Assert.That(markers, Has.Length.EqualTo(8));
        var cast = rows.Single(row => row["kind"] == "cast" && row["id"] == "25302");
        Assert.That(markers.Take(4).All(marker => rows.ToList().IndexOf(marker) < rows.ToList().IndexOf(cast)), Is.True);
        var cues = f.Scenario.Encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId == 25303).ToArray();
        Assert.That(markers.Take(4).Select(marker => marker["actor"]), Is.EquivalentTo(
            cues.Take(4).Select(cue => f.Game.World.Party.Get(cue.TargetSlot)!.EntityId.ToString("X8"))));
        Assert.That(markers.Skip(4).Select(marker => marker["actor"]), Is.EquivalentTo(
            cues.Skip(4).Select(cue => f.Game.World.Party.Get(cue.TargetSlot)!.EntityId.ToString("X8"))));
        Assert.That(markers.Skip(4).All(marker => float.Parse(marker["t"], CultureInfo.InvariantCulture) > 44 &&
            float.Parse(marker["t"], CultureInfo.InvariantCulture) < 51.1f), Is.True);
    }

    private sealed class Resolver(bool owned) : IDsrNpcCombatResolver, IDsrEncounterIncomingResolver
    {
        internal readonly List<(string Step, float At)> Steps = [];
        public void ConfigurePartyAtStart(SimWorld world)
        {
            foreach (var npc in world.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = null; return false; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid execution) => false;
        public void PrepareEncounterIncoming(DsrScenario scenario, Cue cue, EnemyActionContext context)
        {
            if (cue.Kind != "Resolve" || cue.ActionId is not (25303 or 25582)) return;
            Steps.Add(("prepare", scenario.Encounter.Time));
            Assert.That(context.Outcomes.All(outcome => outcome.VisualHit && outcome.Damage == null), Is.True);
            context.RegisterExternalResponse(() =>
            {
                Steps.Add(("release", scenario.Encounter.Time));
                if (!owned) return EnemyActionResponseDisposition.Fallback;
                context.Caster.Casting.NativeActionEffect((uint)cue.ActionId, .6f, (ushort)cue.ActionId, 0, ActionType.Action, 0,
                    position: context.Caster.Position, animationTargetId: context.Caster.GameObjectId,
                    targets: context.Hits.Select(target => new ActionEffectTarget(target.GameObjectId,
                        [ActionEffectEntry.ActionMarker((uint)cue.ActionId)])).ToArray());
                return EnemyActionResponseDisposition.Owned;
            });
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal readonly Resolver Resolver;
        internal Fixture(bool owned)
        {
            Fake.BattleCharas.Player.ClassJob = 24;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Resolver = new(owned);
            Scenario = new(DsrStart.P1Knights, () => true, Resolver, profileSet: DsrProfileSet.PinnedDevelopment);
            Fake.Timeline.Clock = () => Scenario.Encounter?.Time ?? 0;
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        }
        internal void Advance(float at)
        {
            var budget = 3000;
            while (Scenario.Encounter.Time < at) { Assert.That(budget--, Is.Positive); Frame(); }
        }
        private void Frame() => Fake.Frame(.025f, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
