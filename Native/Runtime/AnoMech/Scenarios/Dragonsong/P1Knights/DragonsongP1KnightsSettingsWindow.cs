using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

public sealed class DragonsongP1KnightsSettingsWindow
{
    public DragonsongP1KnightsStateOverrides Overrides { get; } = new();

    private static readonly string[] Cardinals = ["Random", "N", "E", "S", "W"];

    public void Draw()
    {
        if (ImGui.Button("Auto")) ResetAll();
        if (!SettingsGrid.Begin("##dsrp1knights")) return;
        SettingsGrid.FightOnlyNote();

        SettingsGrid.Row("Shining Blade start:");
        var cardinal = (Overrides.AdelphelCardinal ?? -1) + 1;
        if (ImGui.Combo("##dsrp1adelphel", ref cardinal, Cardinals, Cardinals.Length))
            Overrides.AdelphelCardinal = cardinal == 0 ? null : cardinal - 1;

        Tristate("First charge:", "##dsrp1turn", "Clockwise", "Counter", Overrides.FirstChargeClockwise, v => Overrides.FirstChargeClockwise = v);
        Tristate("Last dimension:", "##dsrp1dim", "Full (out)", "Empty (in)", Overrides.FullDimension, v => Overrides.FullDimension = v);
        SettingsGrid.End();
    }

    private static void Tristate(string label, string id, string yes, string no, bool? value, System.Action<bool?> set)
    {
        SettingsGrid.Row(label);
        if (ImGui.RadioButton("Auto" + id, value == null)) set(null);
        ImGui.SameLine();
        if (ImGui.RadioButton(yes + id, value == true)) set(true);
        ImGui.SameLine();
        if (ImGui.RadioButton(no + id, value == false)) set(false);
    }

    private void ResetAll()
    {
        Overrides.ShieldBashFirstHolder = null;
        Overrides.HeavensblazeTarget = null;
        Overrides.FirstSlashMarked = null;
        Overrides.AdelphelCardinal = null;
        Overrides.FirstChargeClockwise = null;
        Overrides.Playstation = null;
        Overrides.FullDimension = null;
    }
}
