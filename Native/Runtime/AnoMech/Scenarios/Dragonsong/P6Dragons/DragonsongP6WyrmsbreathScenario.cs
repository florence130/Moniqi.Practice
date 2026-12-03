using System.Numerics;
using AnoMech.Core.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// P6 from the dragons' descent (DescentLead before P6 0): Wyrmsbreath I (fire/ice pairs may cross), Mortal Vow on a DPS, Akh
// Afah, Hallowed Wings I with Nidhogg's Cauterize, and the first vow pass.
public sealed class DragonsongP6WyrmsbreathScenario : DragonsongP6ScenarioBase
{
    public override string Name => "Wyrmsbreath I";
    public override float Offset => 0f;
    protected override float Lead => DescentLead;

    protected override void Stage()
    {
        At(0.1f, () => DragonsongZone.Talk(world, nidhogg, BattleTalkLine.FilthyHumans, BNpcNameId.Nidhogg));
        At(26.5f, () => DragonsongZone.Talk(world, hraesvelgr, BattleTalkLine.ShivaVow, BNpcNameId.Hraesvelgr));
        Wyrmsbreath(Tethers1At, Wyrmsbreath1CastAt, Breaths1At, state.Tethers1, state.Glow1, second: false);
        At(VowApplyAt, ApplyVow);
        AkhAfah(AkhAfah1CastAt, AkhAfah1At);
        HallowedWings(Wings1CastAt, Wings1At, state.Wings1Left, state.Wings1Far, second: false);
        var lane = new Vector3(11f * state.CauterizeLane, 0, 34f * state.CauterizeFrom);
        // He flies up, shows again at the lane's end, dives, and shows again at home.
        At(NidhoggTakesOffAt, () => TakeOffOnceDrawn(nidhogg, NidhoggRises));
        Unseen(NidhoggTakesOffAt + TakeOffHides, () => nidhogg);
        ShownAt(NidhoggTakesOffAt + TakeOffShows, () => nidhogg, new Placement(lane, Facing(state.CauterizeFrom < 0 ? 180f : 0f)));
        At(CauterizeNCastAt, () => nidhogg?.Cast(Actions.CauterizeNidhoggP6));
        Unseen(CauterizeNCastAt + CauterizeLands, () => nidhogg);
        ShownAt(CauterizeNCastAt + CauterizeLands + NidhoggHomeAfterDive, () => nidhogg, new Placement(Nidhogg, Facing(90f)));
        At(PassAt[0], PassVow);
        At(PassAt[0] + 1.5f, () => { });
    }
}
