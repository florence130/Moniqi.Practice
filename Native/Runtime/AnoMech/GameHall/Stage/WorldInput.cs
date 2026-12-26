using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameCamera = FFXIVClientStructs.FFXIV.Client.Game.Camera;
using ScreenPoint = FFXIVClientStructs.FFXIV.Common.Math.Vector2;
using Starlit.World;

namespace Starlit.Stage;

internal sealed unsafe class RoomViewpoint(Vector3 origin, TableLayout layout) : IDisposable
{
    private nint owner;
    private int framing;
    private (float Yaw,float Pitch)? held,previous;
    private int releaseFrames;
    private float lastPitch,yawCorrection;
    private (float yaw,float pitch,float distance,float interp,float saved) original;
    private static GameCamera* Active()
    {
        var manager = CameraManager.Instance();
        return manager == null || manager->ActiveCameraIndex != 0 || manager->GetActiveCamera()!=manager->Camera ? null : manager->Camera;
    }
    internal bool Frame(bool close, bool wide=false)
    {
        var c=Active();
        if(c==null || c->ZoomMode!=CameraZoomMode.ThirdPerson || c->IsEventCameraAutoControl || c->ShouldResetAngles ||
            c->ControlMode is not (CameraControlMode.ThirdPersonFixed or CameraControlMode.ThirdPersonLegacy) ||
            c->MaxDistance<=c->MinDistance || c->DirVMax<=c->DirVMin || !float.IsFinite(c->DirV) || !float.IsFinite(c->Distance)) return false;
        if (owner==0)
        {
            owner=(nint)c; original=(c->DirH,c->DirV,c->Distance,c->InterpDistance,c->SavedDistance);
        }
        if(owner!=(nint)c) return false;
        held=previous=null;releaseFrames=0;yawCorrection=0;
        c->DirH=layout.Yaw;
        c->DirV=Math.Clamp(close?(wide?-.615f:-.65f):-.39f,c->DirVMin,c->DirVMax);
        c->Distance=c->InterpDistance=Math.Clamp(close?(wide?3.65f:2.62f):4.20f,c->MinDistance,c->MaxDistance);
        framing=close&&!wide?36:0;
        lastPitch=c->DirV;
        return true;
    }
    internal void Settle()
    {
        if (framing<=0) return;
        var c=Active(); var d=FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device.Instance();
        if(c==null || (nint)c!=owner || c->IsEventCameraAutoControl || d==null || d->Height<180 ||
            MathF.Abs(c->DirV-lastPitch)>.035f || MathF.Abs(MathF.IEEERemainder(c->DirH-layout.Yaw,MathF.Tau))>.14f || CameraGesture())
        {framing=0;return;}
        // Reframe for this character's camera pivot, then release control back to the player.
        // Wait a frame between nudges because the renderer exposes the last presented view.
        framing--;
        if((framing&1)!=0)return;
        Align(c,layout.Yaw);
        // The upper sign can initially lie just beyond the renderer's top edge.
        // The lower control rail is still in frame in that case.
        float error;
        if(Project(CardRoomDesign.PromptCenter,out var sign))error=.215f-sign.Y/d->Height;
        else if(Project(CardRoomDesign.ControlsCenter,out var rail))error=.46f-rail.Y/d->Height;
        else return;
        if(MathF.Abs(error)<.006f){if(framing<16)framing=0;return;}
        var pitch=Math.Clamp(c->DirV+Math.Clamp(error*.85f,-.055f,.055f),-1.03f,-.43f);
        c->DirV=lastPitch=Math.Clamp(pitch,c->DirVMin,c->DirVMax);
    }
    private static bool CameraGesture()
    {
        var input=UIInputData.Instance();
        return input!=null && (input->CursorInputs.MouseButtonHeldFlags & (MouseButtonFlags.LBUTTON|MouseButtonFlags.RBUTTON))!=0;
    }
    private void Align(GameCamera* camera,float yaw)
    {
        // Account for the game's small remaining horizontal motion after a snap.
        // This is only sampled during the brief framing or hand-selection interval.
        float error=MathF.IEEERemainder(yaw-camera->DirH,MathF.Tau);
        if(!float.IsFinite(error) || MathF.Abs(error)<.001f)return;
        if(MathF.Abs(error)<.11f)yawCorrection=Math.Clamp(yawCorrection+error,-.095f,.095f);
        camera->DirH=MathF.IEEERemainder(yaw+yawCorrection,MathF.Tau);
    }
    internal void HoldForSelection(bool start,bool active)
    {
        var c=Active();var input=UIInputData.Instance();
        if(c==null || (nint)c!=owner || c->IsEventCameraAutoControl || c->ShouldResetAngles ||
            c->ZoomMode!=CameraZoomMode.ThirdPerson || input==null || !input->CursorInputs.IsGameWindowFocused ||
            (input->CursorInputs.MouseButtonHeldFlags&MouseButtonFlags.RBUTTON)!=0)
        {previous=held=null;return;}
        if(start){held=previous??(c->DirH,c->DirV);framing=0;yawCorrection=0;}
        if(held is not { } value)
        {
            if(!CameraGesture())previous=(c->DirH,c->DirV);
            return;
        }
        if(active)releaseFrames=5;
        else if(releaseFrames--<=0 || CameraGesture()){held=null;return;}
        // A hand sweep belongs to the cards. Keep the view where the gesture started,
        // including the native camera's final motion sample on release.
        if(active)
        {
            // Keep the unfiltered position for picking and only consume this left-button
            // gesture, just as the native UI does over an interactive control.
            input->UIFilteredCursorInputs.Clear(false,MouseButtonFlags.LBUTTON);
            if(input->CurrentMouseDragButtons==(byte)MouseButtonFlags.LBUTTON)input->FilterDragInputs();
        }
        if(start || input->CursorInputs.DeltaX!=0)c->DirH=value.Yaw;
        else Align(c,value.Yaw);
        c->DirV=value.Pitch;
    }
    internal void Portrait()
    {
        if(!Frame(true,true))return;
        var c=Active();
        if(c==null || owner!=(nint)c)return;
        c->DirH=MathF.IEEERemainder(layout.Yaw+2.87f,MathF.Tau);c->DirV=Math.Clamp(-.137f,c->DirVMin,c->DirVMax);
        c->Distance=c->InterpDistance=Math.Clamp(3.88f,c->MinDistance,c->MaxDistance);
    }
    internal string Report()
    {
        var c=Active(); if (c==null) return "inactive";
        string At(float x,float y,float z)=>Project(new(x,y,z),out var p)?$"{p.X:F0},{p.Y:F0}":"off";
        string Position(Vector3 v)=>At(v.X,v.Y,v.Z);
        return $"view={c->DirH:F2}/{c->DirV:F2}/{c->Distance:F2} prompt={Position(CardRoomDesign.PromptCenter)} kitty={Position(CardRoomDesign.KittyCenter)} play={Position(CardRoomDesign.PlayCenter)} controls={Position(CardRoomDesign.ControlsCenter)} hand={Position(CardRoomDesign.HandCenter)}";
    }
    public void Dispose()
    {
        var c=Active(); if(owner==0 || c==null || owner!=(nint)c || c->IsEventCameraAutoControl) return;
        owner=0;
        c->DirH=original.yaw; c->DirV=original.pitch;
        c->Distance=original.distance; c->InterpDistance=original.interp; c->SavedDistance=original.saved;
    }
    internal bool Project(Vector3 local, out Vector2 point)
    {
        point=default;
        var c=Active(); if(c==null || !c->SceneCamera.WorldToScreen(origin+layout.Rotate(local),out ScreenPoint v)) return false;
        point=(Vector2)v; return float.IsFinite(point.X)&&float.IsFinite(point.Y);
    }
    internal static (Vector2 Position,bool Down,bool Held,bool Released,bool Allow,Vector2 Motion,Vector2 Size) Mouse()
    {
        var input=UIInputData.Instance(); if(input==null) return default;
        ref var cursor=ref input->CursorInputs;
        var stage=AtkStage.Instance();
        bool allow = cursor.IsGameWindowFocused && (cursor.MouseButtonHeldFlags&MouseButtonFlags.RBUTTON)==0 && stage!=null && stage->AtkCollisionManager!=null &&
            stage->AtkCollisionManager->IntersectingCollisionNode==null;
        const MouseButtonFlags left=MouseButtonFlags.LBUTTON;
        var device=FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device.Instance();
        return (new(cursor.PositionX,cursor.PositionY),(cursor.MouseButtonPressedFlags&left)!=0,
            (cursor.MouseButtonHeldFlags&left)!=0,(cursor.MouseButtonReleasedFlags&left)!=0,allow,
            new(cursor.DeltaX,cursor.DeltaY),device==null?default:new(device->Width,device->Height));
    }
}

// Local visual state from Emote 50. The chair loops use sequencer slot zero on this build.
// Compare the actor and each borrowed value before returning it to its previous state.
internal sealed unsafe class ChairPose(IObjectTable objects, uint id, bool player, Seat seat, bool cushion = false) : IDisposable
{
    private const ushort Pose=643;
    private const byte ChairMode=2;
    private ushort priorSlot,priorBase;
    private CharacterModes priorMode;
    private byte priorParam;
    private nint address;
    private bool applied;
    private Vector3 standingOffset;
    private Character* Find()
    {
        var actor=player?objects.LocalPlayer:objects.SearchById(id);
        if(actor==null || actor.EntityId!=id || actor.Address==0 || address!=0 && actor.Address!=address)return null;
        return (Character*)actor.Address;
    }
    internal string Report()
    {
        var actor=Find(); if(actor==null)return "missing";
        var seq=&actor->Timeline.TimelineSequencer;
        return $"mode={actor->Mode}/{actor->ModeParam} slot={seq->GetSlotTimeline(0)} prior={priorSlot} base={actor->Timeline.BaseOverride} yaw={actor->Rotation:F2} dy={actor->DrawOffset.Y:F3} startY={standingOffset.Y:F3} corrections={corrections} height={actor->Height:F2}";
    }
    internal bool Sit()
    {
        var actor=Find(); if(actor==null || actor->DrawObject==null) return false;
        if(applied)return true;
        if(actor->Mode!=CharacterModes.Normal && actor->Mode!=CharacterModes.None)return false;
        address=(nint)actor;
        priorSlot=actor->Timeline.TimelineSequencer.GetSlotTimeline(0);
        priorBase=actor->Timeline.BaseOverride;
        priorMode=actor->Mode;priorParam=actor->ModeParam;
        standingOffset=actor->DrawOffset;applied=true;
        actor->SetRotation(seat.Yaw);
        actor->SetMode(CharacterModes.InPositionLoop,ChairMode);
        actor->Timeline.BaseOverride=Pose;
        actor->Timeline.TimelineSequencer.PlayTimeline(Pose);
        LevelChair();
        return true;
    }
    private int corrections;
    internal void LevelChair()
    {
        var actor=Find();
        if(!applied || actor==null || actor->Mode!=CharacterModes.InPositionLoop || actor->ModeParam!=ChairMode)return;
        // Chair mode supplies horizontal pose alignment as well as a half-unit sink.
        // Leave X/Z alone. The borrowed characters were placed at floor level.
        Vector3 offset=actor->DrawOffset;
        float targetY=standingOffset.Y+(cushion?CardRoomDesign.CushionHeight:0);
        if(MathF.Abs(offset.Y-(standingOffset.Y-.5f))<.015f || cushion && MathF.Abs(offset.Y-standingOffset.Y)<.001f)
        {
            actor->SetDrawOffset(offset.X,targetY,offset.Z);
            corrections++;
        }
    }
    public void Dispose()
    {
        if(!applied)return;
        applied=false;var actor=Find();
        if(actor==null)return;
        bool chair=actor->Mode==CharacterModes.InPositionLoop && actor->ModeParam==ChairMode;
        var current=actor->Timeline.BaseOverride;
        if(current==Pose)actor->Timeline.BaseOverride=priorBase;
        if(!chair || current!=Pose && current!=priorBase) return;
        // The game may cycle from emote/sit to a racial s_pose loop while seated.
        // Let SetMode end it, and never replay a pose over an intervening non-chair action.
        actor->SetMode(priorMode,priorParam);
        if(cushion && MathF.Abs(actor->DrawOffset.Y-standingOffset.Y-CardRoomDesign.CushionHeight)<.001f)
            actor->SetDrawOffset(standingOffset.X,standingOffset.Y,standingOffset.Z);
        if(actor->Timeline.TimelineSequencer.GetSlotTimeline(0)==Pose && priorSlot!=0)
            actor->Timeline.TimelineSequencer.PlayTimeline(priorBase!=0?priorBase:priorSlot);
    }
}
