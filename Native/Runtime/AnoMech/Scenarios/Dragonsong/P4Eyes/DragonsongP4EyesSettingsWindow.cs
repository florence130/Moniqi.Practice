using AnoMech.Core.Game.Party;
using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

public sealed class DragonsongP4EyesSettingsWindow
{
    public DragonsongP4EyesStateOverrides Overrides { get; } = new();

    private static readonly string[] RedSets = ["Random", "DPS", "Tanks + healers", "Tanks + melee"];

    public void Draw()
    {
        if (ImGui.Button("Auto")) ResetAll();
        if (!SettingsGrid.Begin("##dsrp4eyes")) return;
        SettingsGrid.FightOnlyNote();

        SettingsGrid.Row("Hatebound red:");
        var set = Overrides.InitialRed switch
        {
            null => 0,
            [PartyRole.MeleeDpsA, ..] => 1,
            [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, ..] => 2,
            _ => 3,
        };
        if (ImGui.Combo("##dsrp4red", ref set, RedSets, RedSets.Length))
            Overrides.InitialRed = set switch
            {
                1 => [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps],
                2 => [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer],
                3 => [PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB],
                _ => null,
            };
        SettingsGrid.End();
    }

    private void ResetAll()
    {
        Overrides.InitialRed = null;
        Overrides.DivePicks = null;
    }
}
