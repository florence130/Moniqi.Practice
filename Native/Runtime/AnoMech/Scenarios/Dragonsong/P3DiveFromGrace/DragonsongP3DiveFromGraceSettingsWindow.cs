using Dalamud.Bindings.ImGui;

namespace AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

public sealed class DragonsongP3DiveFromGraceSettingsWindow
{
    public DragonsongP3DiveFromGraceStateOverrides Overrides { get; } = new();

    private static readonly string[] ArrowPatterns = ["Random", "1", "2", "1 + 2", "3", "1 + 3", "2 + 3"];
    private static readonly string[] Cardinals = ["Random", "N", "E", "S", "W"];
    private static readonly string[] Intercardinals = ["Random", "NE", "SE", "SW", "NW"];
    private static readonly string[] TowerLayouts = ["Random", "2 2 2 2", "1 1 2 4", "4 2 1 1", "1 1 3 3", "1 2 2 3"];

    public void Draw()
    {
        if (ImGui.Button("Auto")) ResetAll();
        if (!SettingsGrid.Begin("##dsrp3dive")) return;
        SettingsGrid.FightOnlyNote();

        Tristate("First combo:", "##dsrp3wheel", "Lash (in/out)", "Gnash (out/in)", Overrides.LashFirst, v => Overrides.LashFirst = v);
        Tristate("Second combo:", "##dsrp3wheel2", "Lash (in/out)", "Gnash (out/in)", Overrides.SecondLashFirst, v => Overrides.SecondLashFirst = v,
            Overrides.LashFirst == null ? "Auto" : "Same as first");
        Tristate("Second in line:", "##dsrp3second", "Arrows", "High Jumps", Overrides.SecondArrows, v => { Overrides.SecondArrows = v; Overrides.ArrowGroups = null; });

        SettingsGrid.Row("Arrow groups:");
        var arrows = Overrides.ArrowGroups ?? 0;
        if (ImGui.Combo("##dsrp3arrows", ref arrows, ArrowPatterns, ArrowPatterns.Length))
        {
            Overrides.ArrowGroups = arrows == 0 ? null : arrows;
            Overrides.SecondArrows = null;
        }

        SettingsGrid.Row("Four towers:");
        var layout = Overrides.FourTowerCounts switch { null => 0, [2, 2, 2, 2] => 1, [1, 1, 2, 4] => 2, [4, 2, 1, 1] => 3, [1, 1, 3, 3] => 4, [1, 2, 2, 3] => 5, _ => 0 };
        if (ImGui.Combo("##dsrp3towers", ref layout, TowerLayouts, TowerLayouts.Length))
            Overrides.FourTowerCounts = layout switch { 1 => [2, 2, 2, 2], 2 => [1, 1, 2, 4], 3 => [4, 2, 1, 1], 4 => [1, 1, 3, 3], 5 => [1, 2, 2, 3], _ => null };

        SettingsGrid.Row("First Drachenlance:");
        var cardinal = (Overrides.DrachenlanceCardinal ?? -1) + 1;
        if (ImGui.Combo("##dsrp3lance", ref cardinal, Cardinals, Cardinals.Length))
            Overrides.DrachenlanceCardinal = cardinal == 0 ? null : cardinal - 1;

        SettingsGrid.Row("Tethering drake:");
        var drake = (Overrides.TetheringDrake ?? -1) + 1;
        if (ImGui.Combo("##dsrp3drake", ref drake, Intercardinals, Intercardinals.Length))
            Overrides.TetheringDrake = drake == 0 ? null : drake - 1;
        SettingsGrid.End();
    }

    private static void Tristate(string label, string id, string yes, string no, bool? value, System.Action<bool?> set, string auto = "Auto")
    {
        SettingsGrid.Row(label);
        if (ImGui.RadioButton(auto + id, value == null)) set(null);
        ImGui.SameLine();
        if (ImGui.RadioButton(yes + id, value == true)) set(true);
        ImGui.SameLine();
        if (ImGui.RadioButton(no + id, value == false)) set(false);
    }

    private void ResetAll()
    {
        Overrides.JumpOrder = null;
        Overrides.ArrowGroups = null;
        Overrides.SecondArrows = null;
        Overrides.LashFirst = null;
        Overrides.SecondLashFirst = null;
        Overrides.FourTowerCounts = null;
        Overrides.DrachenlanceCardinal = null;
        Overrides.TetheringDrake = null;
    }
}
