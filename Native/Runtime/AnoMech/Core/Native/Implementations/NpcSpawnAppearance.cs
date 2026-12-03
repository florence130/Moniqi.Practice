using AnoMech.Core.SimObjects;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

internal static class NpcSpawnAppearance
{
    internal static NpcAppearance FromSheets(BNpcBase npc)
    {
        var e = npc.NpcEquip.Value;
        var c = npc.BNpcCustomize.Value;
        static uint Armor(uint model, uint stain) => model | (stain & 0xFF) << 24;
        static ulong Weapon(ulong model, uint stain, uint stain2) => model | (ulong)(stain & 0xFF) << 48 | (ulong)(stain2 & 0xFF) << 56;
        return new NpcAppearance(
            Weapon(e.ModelMainHand, e.DyeMainHand.RowId, e.Dye2MainHand.RowId),
            Weapon(e.ModelOffHand, e.DyeOffHand.RowId, e.Dye2OffHand.RowId),
            [Armor(e.ModelHead, e.DyeHead.RowId), Armor(e.ModelBody, e.DyeBody.RowId),
                Armor(e.ModelHands, e.DyeHands.RowId), Armor(e.ModelLegs, e.DyeLegs.RowId),
                Armor(e.ModelFeet, e.DyeFeet.RowId), Armor(e.ModelEars, e.DyeEars.RowId),
                Armor(e.ModelNeck, e.DyeNeck.RowId), Armor(e.ModelWrists, e.DyeWrists.RowId),
                Armor(e.ModelRightRing, e.DyeRightRing.RowId), Armor(e.ModelLeftRing, e.DyeLeftRing.RowId)],
            [(byte)c.Race.RowId, c.Gender, c.BodyType, c.Height, (byte)c.Tribe.RowId, c.Face,
                c.HairStyle, c.HairHighlight, c.SkinColor, c.EyeHeterochromia, c.HairColor,
                c.HairHighlightColor, c.FacialFeature, c.FacialFeatureColor, c.Eyebrows,
                c.EyeColor, c.EyeShape, c.Nose, c.Jaw, c.Mouth, c.LipColor, c.BustOrTone1,
                c.ExtraFeature1, c.ExtraFeature2OrBust, c.FacePaint, c.FacePaintColor]);
    }
}
