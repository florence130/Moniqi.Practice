using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class CombatManualCatalogTests
{
    private static IEnumerable<TestCaseData> Jobs()
    {
        foreach (var level in new[] { 90, 100 })
        foreach (var job in CombatJobCatalog.Jobs)
            yield return new TestCaseData(level, job.JobId, job.Key).SetName($"ManualCatalog_{level}_{job.Key}");
    }

    private sealed class Duo : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint job)
        {
            var seats = new LocalPartyProvider().Roster(job).ToArray();
            var partner = Array.FindIndex(seats, seat => seat is BotSlot);
            return seats.Select((seat, index) => index == partner || seat is PlayerSlot ? seat : null).ToArray();
        }
    }

    [TestCaseSource(nameof(Jobs))]
    public void OpeningButtonsReachRelease(int level, uint job, string key) =>
        Assert.That(CheckButtons(level, job, key, party: false), Is.Positive);

    [TestCase(90)]
    [TestCase(100)]
    public void ManualRecipientsIncludeLivingAlliesAndFallenMembers(int level)
    {
        var total = 0;
        Assert.Multiple(() =>
        {
            foreach (var job in CombatJobCatalog.Jobs)
                total += CheckButtons(level, job.JobId, job.Key, party: true);
            Assert.That(total, Is.Positive);
        });
    }

    [TestCase(90, 24u, 137u)]
    [TestCase(100, 24u, 137u)]
    [TestCase(90, 33u, 3613u)]
    [TestCase(100, 33u, 3613u)]
    [TestCase(90, 40u, 24302u)]
    [TestCase(100, 40u, 24302u)]
    [TestCase(90, 40u, 24298u)]
    [TestCase(100, 40u, 24298u)]
    public void PeriodicOnlyButtonHealsTheRightPartyMembers(int level, uint job, uint button) =>
        Assert.That(CheckButtons(level, job, CombatJobCatalog.Find(job)!.Key, party: true, only: button), Is.EqualTo(1));

    [TestCase(90)]
    [TestCase(100)]
    public void SummonerPhysickHealsOnlyTheSelectedAlly(int level) =>
        Assert.That(CheckButtons(level, 27, "SMN", party: true, only: 16230), Is.EqualTo(1));

    private static int CheckButtons(int level, uint job, string key, bool party, uint? only = null)
    {
        var pending = new Queue<uint>();
        var errors = new List<string>();
        var checkedButtons = new List<string>();
        var first = true;
        do
        {
            var fake = FakeGame.Install();
            var native = fake.BattleCharas.Player;
            native.ClassJob = (byte)job;
            native.Level = (byte)level;
            native.Mana = native.MaxMana = 10000;
            native.Health = native.MaxHealth = 150000;
            using var game = new Game();
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), game);
            using var runtime = new ClientCombatRuntime(game);
            Action<double>? advance = null;
            void Wait(double seconds)
            {
                while (seconds > .000001)
                {
                    var step = Math.Min(seconds, .05);
                    fake.Frame((float)step, game.Tick);
                    advance?.Invoke(game.Events.Elapsed);
                    seconds -= step;
                }
            }
            game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
            Wait(.1);
            var sync = level == 90;
            IPartyProvider roster = party ? new Duo() : new LocalPartyProvider { Solo = true };
            TrainingScenario scenario = sync ? new TrainingScenario(1, 90) { UsesSelectedProfile = true } : new Training100Scenario(1, false);
            game.StartScenario(new(scenario, roster, null, 0, 7));
            Wait(.5);
            var player = game.Player!;
            var dummy = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive);
            player.SetPosition(dummy.Position - Vector3.UnitZ * 1.5f);
            var ally = game.World.Party.AllMembers().OfType<SimPartyNpc>().SingleOrDefault();
            if (ally != null)
            {
                ally.AiEnabled = false;
                ally.SetPosition(player.Position + Vector3.UnitX * 5);
            }
            Wait(.05);
            var model = sync ? CombatAllJobsManualInputTests.BindPreset(runtime, player, job, out advance) : game.PartyCombat!.Model(player)!;
            if (first)
            {
                first = false;
                foreach (var a in model.Actions().Where(a => a.Ready && a.Kind != "limitbreak" && a.ActionId != 0 && a.UnlockLevel <= level)
                    .DistinctBy(a => a.ActionId))
                {
                    if (only.HasValue)
                    {
                        if (a.ActionId == only.Value) pending.Enqueue(a.ActionId);
                        continue;
                    }
                    var row = model.NativeMetadata(a.ActionId);
                    if (row == null) { errors.Add($"{a.Key} {a.ActionId} missing metadata"); continue; }
                    var allyOnly = a.Resurrection || !row.CanTargetSelf && !row.CanTargetHostile && (row.CanTargetParty || row.CanTargetAlly);
                    if (party ? !row.CanTargetParty && !allyOnly : allyOnly) continue;
                    pending.Enqueue(a.ActionId);
                }
            }
            if (pending.Count == 0) break;
            var id = pending.Dequeue();
            var skill = model.SelectManualAction(id, allowQueue: false);
            if (skill == null) { errors.Add($"{id} selection"); continue; }
            if (id == CombatMnkMovementAdmission.ActionId)
            {
                player.SetPosition(dummy.Position - Vector3.UnitZ * (dummy.HitboxRadius + player.HitboxRadius + 4));
                Wait(.05);
            }
            var meta = model.NativeMetadata(id)!;
            var ground = !meta.CanTargetSelf && !meta.CanTargetHostile && !meta.CanTargetParty && !meta.CanTargetAlly;
            if (skill.Resurrection) ally!.OnKilled(false);
            if (only.HasValue)
            {
                player.ApplyDamage(30000, 7);
                ally!.ApplyDamage(30000, 7);
            }
            var target = party && (!only.HasValue || meta.CanTargetParty) ? ally!.GameObjectId.Id : ground ? CombatDsrLeyLinesRules.GroundTarget : meta.CanTargetHostile ? dummy.GameObjectId.Id : player.GameObjectId.Id;
            Vector3? point = ground ? player.Proxy!.Position : null;
            if (point.HasValue) fake.PlayerInput.AcceptedGroundAction = (1, id, point.Value);
            var input = new PlayerAction(skill.CastSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, id, target, skill.CastSeconds, 1, point);
            var label = $"{key}/{level}/{skill.Key}/{id}";
            try
            {
                var before = fake.BattleCharas.ActionEffects.Count;
                if (!runtime.OwnsAction(input)) { errors.Add(label + " unowned"); continue; }
                if (sync) runtime.BeginPlayerModelInput(input, false, () => { });
                else runtime.ObserveAccepted(input);
                Wait(skill.CastSeconds);
                var release = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
                var response = sync ? runtime.CompletePlayerModelInput(release, () => { }) : runtime.Prepare(release)?.Commit();
                if (only == 16230)
                {
                    Assert.That(skill.HealingPotency, Is.EqualTo(400));
                    Assert.That(skill.CastSeconds, Is.Positive);
                    Wait(2);
                    var heal = runtime.Results.Single(r => r.ActionId == id && r.SourceEntityId == player.EntityId && r.AppliedDelta > 0);
                    Assert.That(heal.TargetEntityId, Is.EqualTo(ally!.EntityId));
                    Assert.That(heal.HealthAfter, Is.GreaterThan(heal.HealthBefore));
                }
                else if (only.HasValue)
                {
                    var marker = fake.BattleCharas.ActionEffects.Skip(before).Single(p => p.Source == player.EntityId && p.Effect.ActionId == id).Effect;
                    Assert.That(marker.AnimationTarget?.Id, Is.EqualTo(target), label);
                    Assert.That(runtime.Results.Any(r => r.ActionId == id && r.AppliedDelta > 0), Is.False, label);
                    Wait(5);
                    var heals = runtime.Results.Where(r => r.ActionId == id && r.SourceEntityId == player.EntityId &&
                        r.State == "applied" && r.HealthAfter > r.HealthBefore && r.AppliedDelta > 0).ToArray();
                    Assert.That(heals.Any(r => r.TargetEntityId == ally!.EntityId), Is.True, label);
                    Assert.That(heals.Any(r => r.TargetEntityId == player.EntityId), Is.EqualTo(id != 137), label);
                }
                else Wait(skill.Resurrection ? 10 : 1.5);
                if (skill.Resurrection && ally!.Dead) errors.Add(label + " did not revive the selected member");
                if (response != PlayerActionResponseDisposition.Owned || model.Faulted)
                {
                    object? Field(string name) => typeof(ClientCombatRuntime).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(runtime);
                    errors.Add($"{label} {response} {model.Failure} {model.UnsupportedActionReason} {Field("playerInputFailureContext")} {Field("playerModelFailure")}");
                }
                else
                {
                    var effects = fake.BattleCharas.ActionEffects.Skip(before).Where(e => e.Source == player.EntityId &&
                        (e.Effect.SourceSequence == input.SourceSequence || e.Effect.ActionId == skill.ActionId || e.Effect.ActionId == id))
                        .Select(e => e.Effect).ToArray();
                    if (effects.Length != 1 || effects[0].SourceSequence != input.SourceSequence ||
                        effects[0].ActionId != skill.ActionId && effects[0].ActionId != id)
                        errors.Add($"{label} expected one release with the original input, received [{string.Join(", ", effects.Select(e => $"{e.ActionId}/{e.SourceSequence}"))}]");
                    else checkedButtons.Add(skill.Key + "/" + id);
                }
            }
            catch (Exception error) { errors.Add(label + " " + error.Message); }
        } while (pending.Count != 0);
        TestContext.Out.WriteLine($"{key} {level} checked={checkedButtons.Count} {string.Join(' ', checkedButtons)}");
        Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
        return checkedButtons.Count;
    }
}
