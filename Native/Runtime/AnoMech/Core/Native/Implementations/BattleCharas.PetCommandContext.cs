#nullable enable
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
namespace AnoMech.Core.Native.Implementations;
internal sealed unsafe partial class BattleCharas : ICombatPetCommandContext
{
    public CombatPetCommandContext ReadPetCommandContext(uint ownerEntityId)
    {
        var manager=CharacterManager.Instance();BattleChara* owner=null;
        if(manager!=null)for(var i=0;i<manager->BattleCharas.Length;i++)
        {var actor=manager->BattleCharas[i].Value;if(actor!=null&&actor->EntityId==ownerEntityId){owner=actor;break;}}
        if(owner==null)return new(ownerEntityId,null,false,null,null,null,null,"Owner is absent from the native character manager.");
        var pet=manager->LookupPetByOwnerObject(owner);
        CombatPetIdentity? identity=pet==null?null:new(pet->EntityId,pet->OwnerId,(uint)pet->ModelContainer.ModelCharaId,(byte)pet->BattleNpcSubKind);
        var local=LocalPlayer.Exists&&LocalPlayer.EntityId==ownerEntityId;
        var ui=local?UIState.Instance():null;
        if(ui==null)return new(ownerEntityId,identity,local,null,null,null,null,local?"Native UI buddy context is unavailable.":"NPC owner has no local-player Buddy UI context.");
        var info=ui->Buddy.PetInfo;var member=info.Pet;
        var mirrored=member!=null&&SourceJobGaugeMirror.IsMirroredArenaBuddyPet(ownerEntityId,member->EntityId);
        return new(ownerEntityId,identity,true,member==null?null:member->EntityId,member==null?null:member->DataId,info.Order,info.Stance,"Readonly native lookup and local Buddy values; no command permission is inferred.",mirrored);
    }
}
