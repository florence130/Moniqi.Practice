using System.Collections.Generic;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Plugin.Services;

namespace Starlit.Stage;

// Only change the draw bits of these actors during an owned visit. The host still
// supplies names and no nameplate configuration setting is changed.
internal sealed class RoomPlates : IDisposable
{
    private readonly INamePlateGui gui;
    private readonly ulong self;
    private readonly uint left, right;
    internal bool AtTable { get; private set; }
    internal RoomPlates(INamePlateGui gui,ulong self,uint left,uint right)
    {
        this.gui=gui; this.self=self; this.left=left; this.right=right;
        gui.OnDataUpdate+=Filter;
        gui.RequestRedraw();
    }
    internal void SetSeated(bool seated)
    {
        if (AtTable==seated) return;
        AtTable=seated;
        gui.RequestRedraw();
    }
    private void Filter(INamePlateUpdateContext _,IReadOnlyList<INamePlateUpdateHandler> plates)
    {
        foreach(var plate in plates)
        {
            var id=plate.GameObjectId;
            if (id==self && AtTable || id!=0 && (id==left || id==right))
            {
                // NamePlateObjectIntArrayData.VisibilityFlags: name 1, gauge 2, timeline 4.
                plate.VisibilityFlags &= AtTable ? ~3 : ~2;
            }
        }
    }
    public void Dispose()
    {
        gui.OnDataUpdate-=Filter;
        gui.RequestRedraw();
    }
}
