using System;
using Lumina.Excel.Sheets;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Native.Implementations;

// Resolve only local humanoid customization. Neither character assets nor appearance
// bytes are serialized into room settings. Bot equipment still comes from the job.
internal static class PracticeNpcLook
{
    internal static int Resolve(string query)
    {
        query = query.Trim();
        if (int.TryParse(query, out var id))
        {
            if (TryRead(id, out _)) return id;
            throw new InvalidOperationException("这个 NPC 编号没有可用的人形外观。");
        }
        var match = 0;
        foreach (var row in Plugin.DataManager.GetExcelSheet<ENpcResident>())
        {
            if (row.RowId <= match || !string.Equals(row.Singular.ToString(), query, StringComparison.OrdinalIgnoreCase)) continue;
            if (TryRead((int)row.RowId, out _)) match = (int)row.RowId;
        }
        return match != 0 ? match : throw new InvalidOperationException("本机未找到可用的人形外观，请输入 NPC 全名或 ENpcBase 编号。");
    }

    internal static bool TryRead(int id, out ENpcBase row)
    {
        row = default;
        return AiBonusSettings.IsNpc(id) && Plugin.DataManager.GetExcelSheet<ENpcBase>().TryGetRow((uint)id, out row) &&
            row.ModelChara.RowId == 0 && row.Race.RowId is >= 1 and <= 8 && row.Gender <= 1 &&
            row.Tribe.RowId is >= 1 and <= 16 && (row.Tribe.RowId + 1) / 2 == row.Race.RowId &&
            row.BodyType == 1 && row.Face != 0 && row.HairStyle != 0;
    }

    internal static void Copy(ENpcBase row, Span<byte> face)
    {
        ReadOnlySpan<byte> values = [(byte)row.Race.RowId, row.Gender, row.BodyType, row.Height, (byte)row.Tribe.RowId,
            row.Face, row.HairStyle, row.HairHighlight, row.SkinColor, row.EyeHeterochromia, row.HairColor,
            row.HairHighlightColor, row.FacialFeature, row.FacialFeatureColor, row.Eyebrows, row.EyeColor, row.EyeShape,
            row.Nose, row.Jaw, row.Mouth, row.LipColor, row.BustOrTone1, row.ExtraFeature1, row.ExtraFeature2OrBust,
            row.FacePaint, row.FacePaintColor];
        values.CopyTo(face);
    }
}
