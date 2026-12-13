using AnoMech.Core.Combat;
using System.Text.Json;

var checks = new List<string>();
void Check(bool result, string name) { if (!result) throw new Exception(name); checks.Add(name); Console.WriteLine("PASS " + name); }
if (args.Length > 0 && args[0] == "--fflogs") { FFLogsImportTests.Run(Check); Console.WriteLine($"RESULT {checks.Count} offline synthetic fixture checks passed"); return; }
var catalog = CombatActionCatalog.FromJson(File.ReadAllText(args[0]));
Check(catalog.Count == 1212, "CN source imported 1212 PvE player-action rows");
Check(catalog.TryGet(190, out var physick) && physick!.Effects.Length == 1, "Physick has one source-backed effect");
var effect = physick!.Effects[0];
Check(effect.Kind == CombatEffectKind.Heal && effect.Source.Sheet == "ActionTransient" && effect.Source.RowId == 190, "Physick retains exact effect type and provenance");
var globals = new Dictionary<uint, int> { [68] = 28, [72] = 85 };
Check(effect.TryResolvePotency(globals, out var potency, out _) && potency == 450, "Physick source branch evaluates to 450 for supplied raw globals");
globals[72] = 84;
Check(effect.TryResolvePotency(globals, out potency, out _) && potency == 400, "lower branch evaluates to 400");
Check(!effect.TryResolvePotency(new Dictionary<uint, int>(), out _, out var missing) && missing.Contains("68"), "missing raw globals never silently default");
Check(!physick.FullActionModelled && physick.RemainingGaps.Any(g => g.Contains("HP")), "potency definition is not reported as completed HP combat");
Check(catalog.TryGet(17869, out var ruin) && ruin!.Effects[0].TryResolvePotency(new Dictionary<uint, int>(), out potency, out _) && potency == 150, "static direct damage potency is independently available");
Check(catalog.TryGet(17864, out var bio) && bio!.Effects[0].Kind == CombatEffectKind.DamageOverTime && bio.Effects[0].DurationSeconds == 30, "DoT duration retained from source");
Check(!bio!.Effects[0].TryResolvePotency(globals, out _, out _) && bio.Effects[0].TickIntervalSeconds == null, "unresolved periodic status and ticks cannot execute as a guessed interval");
Check(catalog.TryGet(37, out var combo) && combo!.ComboActionId == 31 && combo.SecondaryEffects is { Length: 1 } &&
    CombatSecondaryEffects.Rejection(combo, [CombatSecondaryEffects.UnknownDescription]) != null,
    "combo predecessor and primary retained without admitting its unsupported companion effects");
Check(!PotencyExpressionEvaluator.TryEvaluate("<sheet(Action,1)>", globals, out _, out _), "unsupported macros rejected");
Check(!PotencyExpressionEvaluator.TryEvaluate("<if([gnum68==28],450)>", globals, out _, out _), "malformed conditional rejected");
Check(!PotencyExpressionEvaluator.TryEvaluate("100001", globals, out _, out _), "out-of-bound potency rejected");
Check(!catalog.TryGet(999999, out _), "unknown action has no fallback numeric effect");
CatalogComponentTests.Run(Check, catalog);
NumericTests.Run(Check);
LiveProfileComparison.Run(Check);
EquipmentSyncTests.Run(Check);
ProfileBuilderTests.Run(Check);
NpcOrdinaryStateTests.Run(Check);
File.WriteAllText(args[1], JsonSerializer.Serialize(new { Passed = checks.Count, Checks = checks, NativeExecuted = false }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"RESULT {checks.Count} passed");
