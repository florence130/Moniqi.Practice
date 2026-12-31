using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using Lumina;
using Lumina.Data;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private static IEnumerable<string> Level80Jobs() => CombatJobCatalog.Jobs.Select(job => job.Key);

    [TestCaseSource(nameof(Level80Jobs))]
    public void Level80PolicyKeepsAttackingThroughOwnedRequests(string job)
    {
        var identity = CombatJobCatalog.Jobs.Single(j => j.Key == job);
        var jobId = identity.JobId;
        fake.BattleCharas.Player.ClassJob = (byte)jobId;
        fake.BattleCharas.Player.Level = 80;
        game.Player!.SetPosition(enemy.Position);
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true)
            { JobSync = CombatJobSync.Level80Item475V1 };
        Assert.That(transport.TryBind(game.Player, out var player), Is.True);
        Assert.That(transport.TryBind(enemy, out var boss), Is.True);
        target = boss!;
        var data = CombatJobNativeData.LoadEmbedded();
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) Assert.Ignore("The CN action and weapon sheets are required.");
        playerPolicySheets ??= new(path!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var weapon = AllJobPartyPresets.All.First(p => p.Member.ClassJob == jobId).Member.MainHand;
        var range = playerPolicySheets.GetExcelSheet<Lumina.Excel.Sheets.Item>()!.GetRow(weapon).Unknown3;
        CombatJobActionMetadata? Metadata(uint key)
        {
            if (data.Action(key) is not { } known) return null;
            var row = playerPolicySheets.GetExcelSheet<Lumina.Excel.Sheets.Action>()!.GetRow(key);
            return known with { Range = row.Range == -1 ? range : row.Range,
                AttackType = row.AttackType.RowId is >= 1 and <= 6 ? (byte)row.AttackType.RowId : (byte)1 };
        }
        var config = CombatSyncedJob.Preset80(identity, [jobId], true);
        var id = $"level-80-{job}";
        var fullCatalogReads = 0;
        System.Text.Json.JsonElement Dispatch(object request)
        {
            var payload = System.Text.Json.JsonSerializer.SerializeToElement(request);
            if (payload.GetProperty("op").ValueEquals("actions") && !payload.TryGetProperty("queryProfile", out _) &&
                !payload.TryGetProperty("actionId", out _) && !payload.TryGetProperty("actionKey", out _))
                fullCatalogReads++;
            return engine.Dispatch(payload);
        }
        var model = config.Create(Dispatch, transport, Metadata, results.Add, id, player!,
            data, true, new Rng(1093).Fork, () => engine.SessionRevision(id));
        bridges.Add(model);
        model.SetFriendlyParty([player!]);
        model.SetAutoTarget(target);
        var hp = enemy.Health;
        var actions = new List<(float Time, string Key, bool Gcd)>();
        ushort input = 0;
        string Report() => $"{job} {model.Failure} " + string.Join(' ', actions.Select(a => $"{a.Time:F1}/{a.Key}"));
        for (var step = 0; step < 600; ++step)
        {
            if (CombatJobActionPolicy.Select80(model, target, Metadata, _ => false, false) is { } action)
            {
                actions.Add((step / 10f, action.Key, action.Kind is "weaponskill" or "spell"));
                Assert.That(action.UnlockLevel, Is.LessThanOrEqualTo(80), Report);
                AcceptPlayerPolicyAction(model, action, ++input);
            }
            model.Advance(.1, false);
            if (model.Faulted) Assert.Fail(Report());
            if (job == "NIN" && model.Resource("BUNNY") > 0) Assert.Fail(Report());
        }
        model.Advance(3, false);
        TestContext.Out.WriteLine(Report());
        Assert.That(model.Faulted, Is.False, Report);
        Assert.That(enemy.Health, Is.LessThan(hp), Report);
        Assert.That(actions.Count(a => a.Gcd), Is.GreaterThanOrEqualTo(16), Report);
        Assert.That(actions.Any(a => a.Gcd && a.Time > 54f), Is.True, Report);
        var gcds = actions.Where(a => a.Gcd).Select(a => a.Key).ToArray();
        if (job == "BLM")
        {
            Assert.That(fullCatalogReads, Is.Zero, Report);
            Assert.That(gcds, Does.Contain("FIRE_IV"), Report);
        }
        if (job == "DRG")
        {
            Assert.That(gcds.Take(10), Is.EqualTo(new[] { "TRUE_THRUST", "DISEMBOWEL", "CHAOS_THRUST", "WHEELING_THRUST", "DRAKESBANE",
                "RAIDEN_THRUST", "VORPAL_THRUST", "FULL_THRUST", "FANG_AND_CLAW", "DRAKESBANE" }), Report);
            Assert.That(gcds.Count(a => a == "CHAOS_THRUST"), Is.GreaterThanOrEqualTo(2), Report);
            Assert.That(results.Any(r => r.ActionId == 84 && r.AppliedDelta > 0), Is.True, Report);
        }
        if (job == "MCH") Assert.That(gcds, Does.Contain("BLAZING_SHOT"), Report);
        if (job == "DNC") Assert.That(gcds.SkipWhile(key => key != "DOUBLE_STANDARD_FINISH"),
            Is.SupersetOf(new[] { "CASCADE", "FOUNTAIN" }), Report);
        if (job == "SGE") Assert.That(gcds, Is.SupersetOf(new[] { "EUKRASIAN_DOSIS_II", "DOSIS_II", "PHLEGMA_II" }), Report);
    }
}
