using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Starlit.World;

namespace Starlit.Stage;

// Only short in-world inscriptions use the game's own text nodes. They have no window,
// collision or focus. Geometry, picking and actor animation do not depend on HUD layout.
internal sealed unsafe class WorldLabels : IDisposable
{
    private const uint FirstNode=0x4c530100;
    private const int Capacity = 16;
    private readonly IGameGui gui;
    private readonly IAddonLifecycle lifecycle;
    private readonly List<Label> labels = [];
    private AtkUnitBase* owner;
    private AtkResNode* root;
    private bool disposed;
    internal int Visible {get;private set;}
    internal string Status => owner==null?"unattached":$"{Visible}/{labels.Count} scale={root->ScaleX:F2},{root->ScaleY:F2}";
    private sealed class Label(nint address)
    {
        public AtkTextNode* Node => (AtkTextNode*)address;
        public string? Text;
        public int Size;
        public Ink Ink;
    }
    internal WorldLabels(IGameGui gameGui, IAddonLifecycle life)
    {
        gui=gameGui; lifecycle=life;
        life.RegisterListener(AddonEvent.PreFinalize,"NamePlate",FinalizePlate);
    }
    private void FinalizePlate(AddonEvent evt, AddonArgs args)
    {
        if(args.Addon.Address==(nint)owner) Detach();
    }
    private bool Bind(int count)
    {
        var addon=gui.GetAddonByName<AtkUnitBase>("NamePlate",1);
        if(addon==null || !addon->IsReady || addon->RootNode==null || addon->RootNode->ChildNode==null) return false;
        if (owner!=null && (owner!=addon || root!=addon->RootNode))
        {
            // An unexpected rebuild invalidated the old graph. Never free nodes from a stale root.
            labels.Clear(); owner=null; root=null;
        }
        owner=addon; root=addon->RootNode;
        if(labels.Count>=count) return true;
        if(count>Capacity) throw new InvalidOperationException("Excessive room labels");
        var tail=root->ChildNode; int budget=2048;
        while(tail->PrevSiblingNode!=null && --budget>0) tail=tail->PrevSiblingNode;
        if(budget==0 || tail->ParentNode!=root) return false;
        var space=IMemorySpace.GetUISpace(); if(space==null) return false;
        while(labels.Count<count)
        {
            var t=space->Create<AtkTextNode>(); if(t==null) break;
            t->Type=NodeType.Text; t->NodeId=FirstNode+(uint)labels.Count;
            t->NodeFlags=NodeFlags.AnchorLeft|NodeFlags.AnchorTop|NodeFlags.Enabled;
            t->SetFont(FontType.Axis); t->SetAlignment(AlignmentType.Center);
            t->SetWidth(480); t->SetHeight(54); t->SetAlpha(255); t->SetScale(1,1);
            t->ParentNode=root; t->NextSiblingNode=tail; t->PrevSiblingNode=null;
            tail->PrevSiblingNode=&t->AtkResNode; tail=&t->AtkResNode;
            labels.Add(new((nint)t));
        }
        owner->UldManager.UpdateDrawNodeList();
        return labels.Count>=count;
    }
    private static ByteColor Color(uint rgb) => new(){R=(byte)(rgb>>16),G=(byte)(rgb>>8),B=(byte)rgb,A=255};
    internal void Hide()
    {
        if (owner==null || gui.GetAddonByName<AtkUnitBase>("NamePlate",1)!=owner || owner->RootNode!=root) return;
        foreach(var label in labels)label.Node->ToggleVisibility(false);
        Visible=0;
    }
    internal void Place(SceneFrame frame, WorldModels models, Project project)
    {
        Visible=0;
        if(disposed || !Bind(frame.Marks.Count)) return;
        var sx=root->ScaleX; var sy=root->ScaleY;
        if(sx<.1f || sy<.1f || !float.IsFinite(sx) || !float.IsFinite(sy)) return;
        for(int i=0;i<labels.Count;i++)
        {
            var label=labels[i]; var t=label.Node;
            if(i>=frame.Marks.Count || gui.GameUiHidden || !owner->IsVisible)
            { if(t->IsVisible()) t->ToggleVisibility(false); continue; }
            var m=frame.Marks[i];
            if(!models.Resolve(m,out var point,out var face) || !project(point,out var p)) { if(t->IsVisible()) t->ToggleVisibility(false); continue; }
            int size=(int)Math.Clamp(MathF.Round(m.Size/sy),10,40);
            if(face is { } area)
            {
                if(!Picking.ProjectFace(area,project,out var quad) || !quad.FacesPlayer)
                {t->ToggleVisibility(false);continue;}
                float width=Math.Min(quad.B.X-quad.A.X,quad.C.X-quad.D.X)*.94f;
                float height=Math.Min(quad.D.Y-quad.A.Y,quad.C.Y-quad.B.Y);
                float units=0;
                foreach(var c in m.Text) units+=c==' '? .32f : c<128? .61f : 1f;
                size=(int)Math.Min(size,Math.Min(width/(sx*Math.Max(1,units)),height/sy*.88f));
                if(size<9){t->ToggleVisibility(false);continue;}
            }
            if(label.Text!=m.Text || label.Ink!=m.Ink || label.Size!=size)
            {
                t->FontSize=(byte)size;
                t->TextFlags=TextFlags.Bold|TextFlags.Edge;
                t->TextColor=Color(m.Ink switch { Ink.Red=>0xa31823,Ink.Onyx=>0x192132,Ink.Gold=>0xffdb82,
                    Ink.Subtle=>0xcad6e6,Ink.Selected=>0x84ffdb,_=>0xfffae8 });
                t->EdgeColor=Color(0x10151fu);
                t->SetText(m.Text);
                label.Text=m.Text;label.Ink=m.Ink;label.Size=size;
            }
            var x=(p.X-root->ScreenX)/sx-240;var y=(p.Y-root->ScreenY)/sy-27;
            t->SetPositionFloat(MathF.Round(x),MathF.Round(y));
            if(!t->IsVisible())t->ToggleVisibility(true);
            Visible++;
        }
    }
    private void Detach()
    {
        if(owner==null) return;
        var addon=owner; owner=null;
        if(addon->RootNode==root && root!=null)
        {
            var reclaim=new List<nint>();
            // Traverse from the current root, so only reachable nodes belonging to this stay are freed.
            var node=root->ChildNode; int budget=2048;
            while(node!=null && --budget>0)
            {
                var after=node->PrevSiblingNode;
                uint index=node->NodeId-FirstNode;
                if(index<labels.Count && (nint)labels[(int)index].Node==(nint)node && node->ParentNode==root)
                {
                    var before=node->NextSiblingNode;
                    if(before!=null) before->PrevSiblingNode=after;
                    else if(root->ChildNode==node)root->ChildNode=after;
                    if(after!=null) after->NextSiblingNode=before;
                    node->ParentNode=null;node->NextSiblingNode=null;node->PrevSiblingNode=null;
                    reclaim.Add((nint)node);
                }
                node=after;
            }
            if(reclaim.Count!=0) addon->UldManager.UpdateDrawNodeList();
            foreach(var ptr in reclaim) ((AtkTextNode*)ptr)->Destroy(true);
        }
        labels.Clear(); root=null;Visible=0;
    }
    public void Dispose()
    {
        if(disposed)return; disposed=true;
        lifecycle.UnregisterListener(AddonEvent.PreFinalize,"NamePlate",FinalizePlate);
        if(owner!=null && gui.GetAddonByName<AtkUnitBase>("NamePlate",1)==owner) Detach();
        owner=null; root=null; labels.Clear();
    }
}
