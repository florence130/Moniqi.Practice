using System.Reflection;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ActionLabMotionTests
{
    [Test, Category("InstalledClientIntegration")]
    public void AllJobButtonsCombosAndMotionsMatchInstalledClient()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to check the installed animation rows.");
        using var data = new Lumina.GameData(path!, new Lumina.LuminaOptions
        {
            DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified,
            PanicOnSheetChecksumMismatch = false,
        });
        var property = typeof(Plugin).GetProperty(nameof(Plugin.DataManager), BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = property.GetValue(null);
        try
        {
            DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(data));
            var actions = data.GetExcelSheet<Lumina.Excel.Sheets.Action>()!;
            var sorts = data.GetSubrowExcelSheet<Lumina.Excel.Sheets.PvPActionSort>()!;
            var routes = data.GetExcelSheet<Lumina.Excel.Sheets.ActionComboRoute>()!;
            string[] order = ["", "PLD", "WAR", "DRK", "MNK", "DRG", "NIN", "SAM", "BRD", "MCH", "BLM", "SMN", "RDM",
                "WHM", "SCH", "AST", "tank", "melee", "ranged", "caster", "healer", "GNB", "DNC", "RPR", "SGE", "VPR", "PCT"];
            var checkedJobs = new HashSet<string>();
            foreach (var group in sorts)
            {
                if (group.RowId == 0 || group.RowId >= order.Length) continue;
                string key = order[group.RowId];
                var roots = new List<uint>();
                foreach (var entry in group)
                {
                    uint id = entry.Action.RowId;
                    if (id is 0 or 29054 or 29055 or 29056 or 29711 || ActionLoadout.Common.Contains(id)) continue;
                    if (id < 100)
                    {
                        var combo = new List<uint>();
                        foreach (var step in routes.GetRow(id).Action) if (step.RowId > 0) combo.Add(step.RowId);
                        Assert.That(ActionLoadout.For(key).Combo, Is.EqualTo(combo), key);
                        roots.Add(combo[0]);
                    }
                    else if (entry.Unknown1) roots.Add(id);
                }
                if (group.RowId is >= 16 and <= 20)
                {
                    Assert.That(ActionLoadout.RoleActions(key), Is.EquivalentTo(roots), key);
                    continue;
                }
                checkedJobs.Add(key);
                var set = ActionLoadout.For(key);
                Assert.That(set.Buttons, Is.EquivalentTo(roots), key);
                foreach (var id in set.JobActions.Concat(ActionLoadout.Common).Concat(ActionLoadout.Rewards).Concat(ActionLoadout.Openers))
                {
                    var row = actions.GetRow(id);
                    Assert.That(row.Icon, Is.Positive, $"{key} {id}");
                    if (id is 29106 or 39183 or 39204 or 39209 or 29245 or 41475) continue;
                    var motion = row.AnimationEnd.Value.Key.ExtractText();
                    Assert.That(motion, Is.Not.Empty, $"{key} {id}");
                    Assert.That(data.FileExists($"chara/action/{motion}.tmb"), Is.True, $"{key} {id}");
                }
            }
            Assert.That(checkedJobs, Is.EquivalentTo(CombatJobCatalog.Jobs.Select(job => job.Key)));
        }
        finally { property.SetValue(null, previous); }
    }
}

