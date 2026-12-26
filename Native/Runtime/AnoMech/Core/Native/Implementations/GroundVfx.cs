#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe class GroundVfx : IGroundVfx
{
    // AVFX main headers carry RevisedValuesScale (RvSx/RvSy/RvSz). The shipped field rows below
    // are authored tiny and rely on that revised scale; VfxObject.Scale is our only handle after
    // Create(), so invert it here. Measured from the CN files on 2026-12-17 JST:
    //   377 Ley Lines .315 | 1770 Sacred Soil .066 | 1771 Asylum .067 | 194 Doton .17
    //   691 Slipstream .2 | 1759 Starry Muse .2 | 1219 RPR gate 1.2 | 380 Salted Earth 1
    private static readonly Dictionary<uint, float> RevisedScale = new()
    {
        [377] = .315f, [1770] = .066f, [1771] = .067f, [194] = .17f,
        [691] = .2f, [1759] = .2f, [1219] = 1.2f, [380] = 1f,
    };

    internal static Vector3 FieldScale(uint row) =>
        RevisedScale.TryGetValue(row, out var revised) && revised > 0f ? new Vector3(1f / revised) : Vector3.One;

    public IDisposable? Place(uint vfxRow, Vector3 worldPosition)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !float.IsFinite(worldPosition.LengthSquared()) ||
            !Plugin.DataManager.GetExcelSheet<VFX>().TryGetRow(vfxRow, out var row)) return null;
        var name = row.Location.ExtractText();
        var path = $"vfx/common/eff/{name}.avfx";
        if (name.Length == 0 || !Natives.Data.FileExists(path)) return null;
        return Create(path, worldPosition, FieldScale(vfxRow));
    }

    public ICircleOmen? PlaceCircleOmen(string name, Vector3 worldPosition, float radius)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !float.IsFinite(worldPosition.LengthSquared()) ||
            !float.IsFinite(radius) || radius <= 0 || string.IsNullOrEmpty(name)) return null;
        var path = $"vfx/omen/eff/{name}.avfx";
        return Natives.Data.FileExists(path) ? Create(path, worldPosition, new(radius, 1, radius)) : null;
    }

    private static Instance? Create(string path, Vector3 worldPosition, Vector3 scale)
    {
        var effect = VfxObject.Create(path, string.Empty);
        if (effect == null) return null;
        var instance = new Instance(effect);
        try
        {
            effect->Position = worldPosition;
            effect->Rotation = Quaternion.Identity;
            effect->Scale = scale;
            effect->NotifyTransformChanged();
            effect->SomeFlags &= 0xF7;
            effect->Update(0f);
            effect->UpdateCulling();
            return instance;
        }
        catch { instance.Dispose(); throw; }
    }

    // Explicitly created scene objects are owned by the placement, never by an actor timeline.
    private sealed class Instance(VfxObject* effect) : ICircleOmen
    {
        private VfxObject* current = effect;
        public void SetRadius(float radius)
        {
            if (current == null || !float.IsFinite(radius) || radius <= 0) return;
            current->Scale = new Vector3(radius, 1, radius);
            current->NotifyTransformChanged();
            current->UpdateCulling();
        }

        public void Dispose()
        {
            var owned = current;
            if (owned == null) return;
            current = null;
            owned->CleanupRender();
            owned->Dtor(1);
        }
    }
}
