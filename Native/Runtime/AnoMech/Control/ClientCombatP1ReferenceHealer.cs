#nullable enable
using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using Fight=AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool UsesP1ReferenceHealer(SimCharacter source,CombatJobModelBridge model)
        =>Fight.Of(game.World)?.UsesP1ReferenceHealer(game.World,source,model)==true;

    internal static bool OriginalP1ReferenceAction(CombatJobModelAction action,bool gcd)
        =>gcd?action is {Ready:true,ComboReady:true,Kind:"spell"}&&float.IsFinite(action.CastSeconds)&&action.CastSeconds>=0&&
            (action.CooldownKey=="cd_GCD"||action.SecondaryCooldownKey=="cd_GCD"):
            CombatPlannedNativeInput.IsOriginalInstantAbility(action);

    private CombatJobModelAction? P1ReferenceAction(SimCharacter source,CombatJobModelBridge model,Fight.P1SupportEntry entry,
        Func<uint,CombatJobActionMetadata?> metadata,bool moving)
    {
        var chosen=entry.Action;
        if (entry.Step is { Job: 24 or 28, ReferenceGcd: >= 0, BossBase: > 0 } &&
            Fight.Of(game.World)?.LogTime(game.World) is { } now && P1RecoveryBeforeImpact(source, model, metadata, now, moving) is { } recovery)
        {
            Fight.Of(game.World)!.RecordP1ReferenceDeviation(entry, recovery.ActionId,
                "Heal an in-range party member at risk before the scheduled hit");
            return recovery;
        }
        if(entry.Step.ReferenceGcd>=0&&chosen==25866)
        {
            var enemy=game.World.Children.OfType<SimEnemy>().FirstOrDefault(e=>e.BNpcBaseId==entry.Step.BossBase&&e.IsAlive()&&e.Targetable);
            if(enemy==null||metadata(chosen) is not{} area||SelectEncounterAreaTargets(game.World,source,enemy,area,0).Count<2)
            {
                var weave=Fight.Of(game.World)!.P1ReferenceWeaveDue(game.World,source);
                chosen=moving||weave?17870u:25865u;
                Fight.Of(game.World)!.RecordP1ReferenceDeviation(entry,chosen,"Reference Art of War slot: fewer than two actual in-range enemies; original single-target substitute preserves scheduled ability weave when due");
            }
        }
        else if(entry.Step.ReferenceGcd>=0&&moving&&chosen is 25859 or 25865)
        {
            if(chosen==25865)
            {
                chosen=17870;
                Fight.Of(game.World)!.RecordP1ReferenceDeviation(entry,chosen,"Reference hardcast slot: required actual movement; declared original Ruin II substitute");
            }
        }
        if(chosen==entry.Action)entry.SelectedAction=null;
        return model.Actions(chosen).FirstOrDefault(a=>OriginalP1ReferenceAction(a,entry.Step.ReferenceGcd>=0)&&
            (a.CastSeconds==0||!moving));
    }

    private CombatJobModelAction? P1RecoveryBeforeImpact(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, float now, bool moving)
    {
        return SelectP1RecoveryBeforeImpact(source, model, metadata, now, moving, 1);
    }

    private CombatJobModelAction? SelectP1RecoveryBeforeImpact(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, float now, bool moving, int minimumRecipients)
    {
        var scholar = source.Proxy?.ClassJob == 28;
        var (impact, action) = now switch
        {
            >= 17.31f and < 28.01f when !scholar => (28.01f, DragonsongConstants.ActionId.Heavensblaze),
            >= 39f and < 44.87f => (44.87f, DragonsongConstants.ActionId.HyperdimensionalSlashLaser),
            >= 45.5f and < 51.95f => (51.95f, DragonsongConstants.ActionId.HyperdimensionalSlashLaser),
            >= 51.95f and < 54f when scholar => (60.64f, DragonsongConstants.ActionId.HoliestOfHoly),
            >= 54f and < 60.64f => (60.64f, DragonsongConstants.ActionId.HoliestOfHoly),
            >= 79f and < 88.62f => (88.62f, DragonsongConstants.ActionId.HeavensflameAoe),
            >= 89f and < 101.89f => (101.89f, DragonsongConstants.ActionId.HoliestOfHoly),
            >= 115f and < 121.97f => (121.97f, DragonsongConstants.ActionId.HoliestOfHoly),
            _ => (0f, 0u)
        };
        var lateHoly = now is >= 115f and < 121.97f;
        if (now is >= 115f and < 125f && (game.ActiveScenario is DragonsongRun run ? run.Current : game.ActiveScenario)
                is Scenarios.Dragonsong.P1Knights.DragonsongP1KnightsScenario opening &&
            opening.TryForecastLateHoliest(out var remaining, out _))
        {
            (impact, action) = (now + remaining, DragonsongConstants.ActionId.HoliestOfHoly);
            lateHoly = true;
        }
        if (action == 0 || DragonsongNumbers.P1Hit(action) is not { } hit) return null;
        // The shield bash is single-target. Only a real party deficit before the
        // seven-player stack justifies displacing an attack in the opening sequence.
        var blaze = action == DragonsongConstants.ActionId.Heavensblaze;
        if (blaze)
        {
            if (Fight.Of(game.World)?.P1ReferenceRecoveryRequired(game.World, source, model) != true) return null;
            minimumRecipients = Math.Max(3, minimumRecipients);
        }
        var beforeFlameSpread = action == DragonsongConstants.ActionId.HeavensflameAoe && now < 85.7f;
        var thirdHoly = impact == 101.89f && now >= 94f;
        if (scholar && impact != 60.64f && !thirdHoly && !beforeFlameSpread && !lateHoly) return null;
        var precedingPush = beforeFlameSpread ? DragonsongNumbers.P1Hit(DragonsongConstants.ActionId.FaithUnmoving) : null;
        // Preserve the two planned Raptures when a stationary Medica can still land.
        foreach (var id in scholar ? ScholarGroupHeals : blaze ? new uint[] { 124, 16534 } : new uint[] { 16534, 124 })
        {
            if (metadata(id) is not { EffectRange: > 0 } area || game.World.Party.AllMembers().Count(member =>
                member.IsAlive() && (!blaze || !DamageCheck.IsTank(member)) &&
                (member.Health < member.MaxHealth || scholar && (beforeFlameSpread || thirdHoly)) &&
                (!scholar || member.FindStatus(297,source.GameObjectId) == null) &&
                Vector3.Distance(member.Position, source.Position) <= area.EffectRange &&
                member.Health + (double)member.ConfirmedShieldHp <= (hit.For(member) + (precedingPush?.For(member) ?? 0)) * (1 + IncomingDamage.Variance)) < minimumRecipients) continue;
            if (model.Actions(id).FirstOrDefault(a => OriginalP1ReferenceAction(a, true) && (!moving || a.CastSeconds == 0) &&
                a.CastSeconds + .8f < (scholar && beforeFlameSpread ? 85.7f : impact) - now &&
                (!scholar || a.CastSeconds == 0 || source.PlannedDepartureAt is not { } departure ||
                    game.World.Events.Elapsed + a.CastSeconds < departure)) is { } heal) return heal;
        }
        return null;
    }

    private (SimCharacter? Target, float Until) p1PendingTankHeal;

    private bool TryRecoverP1KnightTank(SimPartyNpc source, CombatJobModelBridge model, out Scenarios.Dsr.DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        // full278: after Heavensflame the local DRG was still below the next Holy despite
        // three Medicas. A single urgent target needs shield/healing even between group slots.
        if (Fight.Of(world)?.LogTime(world) is >= 90f and < 101.89f and var clock &&
            DragonsongNumbers.P1Hit(DragonsongConstants.ActionId.HoliestOfHoly) is { } thirdHoly)
        {
            var remainingToHoly = 101.89f - clock;
            var at = world.Events.Elapsed + remainingToHoly;
            var patients = world.Party.ActiveMembers().Where(m => m.IsAlive() && m.Health < m.MaxHealth &&
                (remainingToHoly <= 7f || m.Health < .35m * m.MaxHealth) &&
                m.Health + (long)(transport != null && transport.TryBind(m, out var token) ? transport.ExactShieldHp(token!, at) : 0) <
                    Math.Min(.95m * m.MaxHealth, thirdHoly.For(m) * (1m + (decimal)IncomingDamage.Variance)))
                .OrderBy(m => m.Health / (decimal)m.MaxHealth).ToArray();
            if (patients.Length != 0 && TryPrepareRaidwideRecovery(source, model, patients, out support,
                    splitParty: true, timeToImpact: remainingToHoly + .6f, coverFirst: true)) return true;
        }
        var opening = (game.ActiveScenario is DragonsongRun run ? run.Current : game.ActiveScenario)
            as Scenarios.Dragonsong.P1Knights.DragonsongP1KnightsScenario;
        float remaining = float.PositiveInfinity;
        int swings = 0;
        var incomingHoly = opening != null && opening.TryForecastLateHoliest(out remaining, out swings)
            ? DragonsongNumbers.P1Hit(DragonsongConstants.ActionId.HoliestOfHoly) : null;
        // Both raid healers can cover the group. A single-target GCD here can consume the last
        // opportunity to save several party members injured by the preceding raidwide.
        if (Fight.Of(world)?.LogTime(world) is >= 115f and < 125f and var now &&
            SelectP1RecoveryBeforeImpact(source, model, id => NpcModelActionMetadata(source, id), now,
                source.MoveDestination != null, 2) is { } groupHeal &&
            BuildModelPlan(source, source, model, groupHeal, true, out var groupCast))
        {
            support = ModelSupport(groupCast!);
            return true;
        }
        var axeTank = world.Party.Get(Fight.P1BashTank(world));
        var knightClock = Fight.Of(world)?.LogTime(world);
        var upcomingAxeSwings = opening != null && knightClock is { } t && opening.LiveAxe
            ? Scenarios.Dragonsong.P1Knights.DragonsongP1KnightsScenario.CountAxeSwings(t, 5f) : 0;
        var axeHit = DragonsongNumbers.P1Hit(DragonsongAutoAttack.Id.SerGrinnaux);
        var target = new[] { Core.Game.Party.PartyRole.MainTank, Core.Game.Party.PartyRole.OffTank }
            .Select(role => world.Party.Get(role)).OfType<SimCharacter>()
            .Where(member => member.IsAlive() && member.Health < member.MaxHealth &&
                axeHit is { } swing && member.Health + (double)member.ConfirmedShieldHp <=
                    (incomingHoly == null ? swing.For(member) * (member == axeTank ? Math.Max(1, upcomingAxeSwings) : 1) : incomingHoly.Value.For(member) +
                        (member == axeTank ? swings * (double)swing.For(member) : 0)) * (1 + IncomingDamage.Variance))
            .OrderBy(member => member.Health + (double)member.ConfirmedShieldHp).FirstOrDefault();
        if (target == null) return false;
        // The caller tries scheduled support next. Yield only for this White Mage's Execution target.
        if (source.ClassJob == 24 && knightClock is { } executionClock && executionClock is >= 69f and <= 75.5f &&
            ReferenceEquals(target, world.Party.Get(Fight.P1ExecutionTank(world))) && Fight.Of(world) is { } executionFight &&
            model.Actions(140).Any(CombatPlannedNativeInput.IsOriginalInstantAbility) &&
            NpcModelActionMetadata(source, 140) is { HasTargetPermissions: true, CanTargetParty: true } bene)
        {
            // Execution can settle just before the slot opens. Never delay an unprotected emergency.
            if (executionClock < 69.8f && ProtectedByInvulnerability(target, 69.8f - executionClock) &&
                Vector3.Distance(source.Position, target.Position) <= bene.EffectiveRange + source.HitboxRadius + target.HitboxRadius) return false;
            var entry = executionFight.PlannedP1Support(world, source, out var planTime)
                .FirstOrDefault(e => e.Step.Key == "p1-ref-benediction" && e.Action == 140);
            if (entry != null && executionFight.EvaluateP1Support(world, source, model, entry, planTime, out _) == Fight.P1SupportReadiness.Ready &&
                executionFight.TryP1SupportTarget(world, source, entry, bene, out var recipient) && ReferenceEquals(recipient, target)) return false;
        }
        var actions = source.ClassJob == 24 ? new uint[] { 3570,16531,135 } : new uint[] { 189,190 };
        foreach (var id in actions)
        {
            // A five-second forecast can span two attacks. After the opener only spend
            // the Scholar's damage GCD on Physick for a critically injured tank.
            if (id == 190 && knightClock > 31.5f && target.Health > .35m * target.MaxHealth) continue;
            // A Physick that lands before a protected axe swing can be lost to the HP floor.
            if (id == 190 && target == axeTank && knightClock is >= 29f and < 38f &&
                opening?.NextAxeImpactIn(knightClock.Value) is { } impact && ProtectedByInvulnerability(target, impact + .1f)) continue;
            // The five-second swing forecast can include two autos. Do not duplicate an in-flight
            // White Mage heal with Physick if the tank can safely take the next swing.
            if (id == 190 && knightClock is >= 4f and < 18f && target.Health > .35m * target.MaxHealth &&
                axeHit is { } nextSwing && target.Health + (double)target.ConfirmedShieldHp > nextSwing.For(target) * (1 + IncomingDamage.Variance) &&
                ReferenceEquals(p1PendingTankHeal.Target, target) && world.Events.Elapsed < p1PendingTankHeal.Until) continue;
            if (id == 189 && Fight.Of(world) is { } fight && model.Resource("AETHERFLOW") <= fight.P1ReservedAetherflow(world,source,model)) continue;
            if (NpcModelActionMetadata(source,id) is not { CanTargetParty: true } meta ||
                Vector3.Distance(source.Position,target.Position) > meta.EffectiveRange + source.HitboxRadius + target.HitboxRadius ||
                model.Actions(id).FirstOrDefault(a => a.Ready && (a.CastSeconds == 0 || source.MoveDestination == null) &&
                    (incomingHoly == null || a.CastSeconds + .8f < remaining)) is not { } heal ||
                !BuildModelPlan(source,target,model,heal,true,out var cast)) continue;
            support = ModelSupport(cast!);
            return true;
        }
        return false;
    }

    private CombatJobModelAction? P1ReferenceFiller(SimCharacter source,CombatJobModelBridge model,
        Func<CombatJobModelAction,bool> admitted,bool moving)
    {
        if(!UsesP1ReferenceHealer(source,model)||Fight.Of(game.World) is not{} fight)return null;
        var next=fight.NextP1ReferenceGcd(game.World,source);
        if(next?.State==Fight.P1SupportState.Pending)return null;
        var job=model.Snapshot.GetProperty("job").GetString();
        var action=model.Actions(job=="WHM"?25859u:moving?17870u:25865u)
            .FirstOrDefault(a=>OriginalP1ReferenceAction(a,true)&&(a.CastSeconds==0||!moving)&&admitted(a));
        if(action!=null&&next!=null)
            next.Deviation="Declared offensive filler: waiting for fixed recovery window or original action/target availability";
        return action;
    }
}
