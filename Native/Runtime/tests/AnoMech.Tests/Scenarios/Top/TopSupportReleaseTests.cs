using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;

namespace AnoMech.Tests;

public sealed class TopSupportReleaseTests
{
    [Test]
    public void ConfirmedSupportIsScopedToCasterActionAndPull()
    {
        var duty = new TopRun(TopRun.BeetleHealth);
        var encounter = (ICombatEncounter90)duty;
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22).ToArray();
        var scholar = AllJobPartyPresets.All.First(p => p.Member.ClassJob == 28).Member;
        roster[(int)PartyRole.ShieldHealer] = new BotSlot(scholar);
        var checkedRelease = false;
        var checkedExpiry = false;
        SimCharacter? caster = null;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => duty, StopAt = 28, PlayerRole = PartyRole.MeleeDpsA,
            WriteArtifactsOnFailure = false, FrameSeconds = .05f,
            BeforeScenario = world =>
            {
                Plugin.Game.GodMode = true;
                world.SeatParty(roster);
                world.PrepareEnemyDamageAbsorption = (_, _) => null;
            },
            Probe = probe =>
            {
                if (checkedRelease)
                {
                    if (!encounter.DeferAreaRecovery(caster!, 186, 4))
                        checkedExpiry = true;
                    return;
                }
                var party = probe.Game.World.Party.FilledSlots();
                var source = party.FirstOrDefault(p => p.role == PartyRole.ShieldHealer).member;
                if (source == null || !encounter.SupportFor(source).Any(r => r.Action == 186))
                    return;
                caster = source;
                encounter.ConfirmSupport(caster, 186);
                Assert.That(encounter.SupportFor(caster).Any(r => r.Action == 186), Is.False);
                Assert.That(encounter.DeferAreaRecovery(caster, 186, 4), Is.True);
                Assert.That(encounter.DeferAreaRecovery(caster, 186, 3), Is.False);
                Assert.That(encounter.DeferAreaRecovery(caster, 185, 4), Is.False);
                Assert.That(encounter.DeferAreaRecovery(party.First(p => p.role == PartyRole.MainTank).member, 186, 4), Is.False);
                checkedRelease = true;
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString);
        Assert.That(checkedRelease, Is.True, result.ToString);
        Assert.That(checkedExpiry, Is.True, result.ToString);
        Assert.That(encounter.DeferAreaRecovery(caster!, 186, 4), Is.False);
    }
}
