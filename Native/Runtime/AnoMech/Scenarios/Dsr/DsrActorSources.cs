namespace AnoMech.Scenarios.Dsr;

internal static class DsrActorSources
{
    public static uint NameId(uint oid) => oid switch
    {
        0x3139 => 3634,
        0x313A => 3639,
        0x313B => 3642,
        0x3130 => 3633,
        0x330F => 3293,
        0x330E => 4385,
        0x2E22 => 11320,
        0x313C or 0x3143 => 3632,
        0x3158 => 3635,
        0x3159 => 3636,
        0x315A => 3637,
        0x315B => 3638,
        0x315C => 3640,
        0x315D => 3641,
        0x315E => 3643,
        0x315F => 3644,
        0x312F => 11321,
        0x313D or 0x313E or 0x3147 or 0x3144 => 3458,
        0x3141 => 11317,
        0x3142 => 11318,
        0x35C9 => 4130,
        0x333D => 1455,
        0x333E => 11313,
        0x333F => 11312,
        0x313F => 11315,
        0x3140 => 11316,
        0x3166 => 3984,
        0x3167 or 0x3156 => 3983,
        0x3168 or 0x3157 => 11314,
        0x3660 => 4386,
        0x3145 => 4954,
        0x33B6 => 3459,
        0x3148 => 11319,
        _ => 0,
    };

    public static uint Oid(string? key) => key switch
    {
        "Helper" => 0x233C,
        "AetherialTear" => 0x330F, "Brightsphere" => 0x330E,
        "SerAdelphel" => 0x3139, "SerGrinnaux" => 0x313A, "SerCharibert" => 0x313B,
        "SerZephirin" => 0x3130, "SerVellguine" => 0x3159, "SerPaulecrain" => 0x315A,
        "SerIgnasse" => 0x315B, "SerJanlenoux" => 0x3158, "SerHermenost" => 0x315C,
        "SerGuerrique" => 0x315D, "SerHaumeric" => 0x315E, "SerNoudenet" => 0x315F, "HolyComet" => 0x312F,
        "NidhoggDrake" => 0x313E, "AzurePrice" => 0x313F, "GildedPrice" => 0x3140,
        "Vedrfolnir" => 0x3166, "Darkscale" => 0x3156, "Vidofnir" => 0x3157,
        "DarkscaleVisual" => 0x3167, "VidofnirVisual" => 0x3168,
        "Estinien" => 0x333F, "Alphinaud" => 0x35C9, "Ysayle" => 0x333E,
        "Haurchefant" => 0x333D, "Spear" or "SpearOfTheFury" => 0x2E22,
        "BossP2" => 0x313C, "BossP3" => 0x313D, "BossP5" => 0x3143,
        "LeftEyeP4" or "LeftEye" => 0x3141, "RightEyeP4" or "RightEye" => 0x3142,
        "NidhoggP4" => 0x3147, "NidhoggP6" => 0x3144, "HraesvelgrP6" => 0x3145,
        "BossP7" or "DragonKingThordan" => 0x3148, "MeteorCircle" => 0x3660,
        "ScarletPrice" => 0x33B6,
        _ => 0
    };
}
