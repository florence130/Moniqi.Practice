using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(.79f, false, "HAKAZE")]
    [TestCase(0f, true, "ENPI")]
    public void DragonsongSamuraiFillsOnlyUnsafeMidareAndKeepsSen(float budget, bool meikyo, string expected)
    {
        var model = PlayerPolicyModel("SAM", new ObserveTransport(transport), level: 90);
        ushort request = 910;
        void Use(uint id)
        {
            AcceptPlayerPolicyAction(model, model.Actions(id).Single(a => a.ActionId == id && a.Ready), ++request);
            model.Advance(3, false);
        }
        Use(7499); // Meikyo Shisui
        Use(7481); // Gekko
        Use(7482); // Kasha
        Use(7480); // Yukikaze
        if (meikyo) Use(7499);

        CombatJobModelAction? Gcd(float seconds, bool holdMidare = false)
        {
            model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P7", MaxCastTime: seconds));
            return CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target,
                model.NativeMetadata, a => a.Kind == "ability" || holdMidare && a.Key == "MIDARE_SETSUGEKKA",
                movementRequired: true, moving: seconds == 0);
        }

        Assert.That(Gcd(.8f)?.Key, Is.EqualTo("MIDARE_SETSUGEKKA"));
        Assert.That(Gcd(budget, holdMidare: true), Is.Null);
        var instant = Gcd(budget);
        Assert.That(instant?.Key, Is.EqualTo(expected));
        AcceptPlayerPolicyAction(model, instant!, ++request);
        model.Advance(3, false);
        Assert.That(model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU"), Is.EqualTo(3));
        Assert.That(model.Resource("MEIKYO_SHISUI"), Is.EqualTo(meikyo ? 3 : 0));
        Assert.That(Gcd(.8f)?.Key, Is.EqualTo("MIDARE_SETSUGEKKA"));
    }
}
