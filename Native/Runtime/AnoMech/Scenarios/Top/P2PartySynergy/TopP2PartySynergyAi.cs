using System;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

public class TopP2PartySynergyAi : TopP2PartySynergyColumnsAi
{
    public override string Name => "NA pf";
    protected override bool CrossInnerRows => false;

    private static readonly PartyRole[] CongaOrder =
    [
        PartyRole.RegenHealer,
        PartyRole.CasterDps,
        PartyRole.MeleeDpsA,
        PartyRole.MainTank,
        PartyRole.OffTank,
        PartyRole.MeleeDpsB,
        PartyRole.PhysRangedDps,
        PartyRole.ShieldHealer,
    ];

    protected override int WestPriority(PartyRole role) => Array.IndexOf(CongaOrder, role);
    protected override int StackToMove(int first, int second) => Math.Min(first, second);

    protected override IAiMove LightPartyColumns()
    {
        return AiMove.Create(
            new(-1.2f, 2),
            new(1.2f, 2),
            new(-8.4f, 2),
            new(8.4f, 2),
            new(-3.6f, 2),
            new(3.6f, 2),
            new(6, 2),
            new(-6, 2)
        ).NaturalOrder();
    }
}
