using System.Collections.Frozen;
using System.Collections.Generic;

namespace AnoMech.Core.Combat.ActionCombat;

// Fixed effects and button replacements share the CN action id. Each consumer reads
// only its own phase. Conditions based on hit results and gauges stay with the owner.
internal static class PvpActionRules
{
    internal abstract record Effect;
    internal sealed record Buff(ushort Status, float Seconds, ushort Param = 0) : Effect;
    internal sealed record Remove(ushort Status) : Effect;
    internal sealed record Mark(ushort Status, float Seconds, ushort Param = 0) : Effect;
    internal sealed record Shield(ushort Status, int Percent, float Seconds) : Effect;
    internal sealed record Cleanse(bool MovementOnly = false) : Effect;
    internal sealed record Dot(ushort Status, int Potency, float Seconds) : Effect;
    internal sealed record Regen(int Percent, float Seconds) : Effect;
    internal sealed record Field(int Potency, float Radius, float Seconds, int Heal = 0, uint Action = 0) : Effect;
    internal readonly record struct Followup(uint? Button, uint Action, float Seconds, int Uses);
    private sealed record Rule(Effect[]? Effects = null, Followup[]? Followups = null);

    internal static ReadOnlySpan<Effect> Effects(uint action) => Rules.GetValueOrDefault(action)?.Effects;
    internal static ReadOnlySpan<Followup> Followups(uint action) => Rules.GetValueOrDefault(action)?.Followups;

    private static Followup Next(uint action, float seconds = 10, int uses = 1) => new(null, action, seconds, uses);
    private static Followup Swap(uint button, uint action, float seconds = 10, int uses = 1) => new(button, action, seconds, uses);

    private static readonly FrozenDictionary<uint, Rule> Rules = new Dictionary<uint, Rule>
    {
        // Common
        { ActionLoadout.Bloodbath, new([new Buff(1677, 45)]) },
        { ActionLoadout.Flare, new([new Mark(64, 10, 5), new Buff(3129, 10, 5)]) },
        { ActionLoadout.Sprint, new([new Buff(1342, 8, 50)]) },

        // PLD
        { 29061, new(Followups: [Next(41428, 15)]) },
        { 29065, new([new Mark(1343, 2)]) },
        { 29067, new([new Shield(3026, 15, 4), new Buff(3188, 8)]) },
        { 29069, new([new Buff(1302, 10)], [Next(29071, 15)]) },
        { 29071, new(Followups: [Next(29072)]) },
        { 29072, new(Followups: [Next(29073)]) },
        { 41428, new(Followups: [Next(41429, 15)]) },
        { 41430, new([new Mark(4283, 10)]) },
        { 41431, new([new Mark(3025, 10), new Buff(3028, 15)], [Swap(29058, 29061, 15), Next(42194, 15)]) },
        { 42194, new([new Remove(3028)]) },

        // WAR
        { 29079, new([new Mark(3029, 10)]) },
        { 29080, new([new Mark(3166, 10)]) },
        { 29081, new([new Mark(1344, 2, 75), new Buff(4284, 15)], [Next(29077, 15)]) },
        { 29082, new([new Buff(3030, 10), new Shield(3031, 20, 10)], [Next(29736, 15)]) },
        { 29083, new([new Buff(1303, 15), new Mark(3021, 15)]) },
        { 29084, new([new Mark(1343, 2)], [Next(41432, 15)]) },

        // DRK
        { 29091, new([new Remove(3034), new Buff(3033, 10)]) },
        { 29094, new(Followups: [Next(29095)]) },
        { 29095, new([new Mark(1345, 2)]) },
        { 29097, new([new Buff(3039, 10), new Buff(3033, 10), new Buff(4290, 15)]) },
        { 41434, new([new Remove(3033), new Buff(4288, 0)]) },
        { 41435, new([new Remove(3033), new Remove(4288), new Buff(4289, 0)]) },
        { 41436, new([new Remove(3033), new Remove(4289)]) },
        { 41437, new([new Remove(4290)]) },

        // GNB
        { 29101, new(Followups: [Swap(29106, 29107)]) },
        { 29102, new(Followups: [Next(29103), Swap(29106, 29108)]) },
        { 29103, new(Followups: [Next(29104), Swap(29106, 29109)]) },
        { 29104, new(Followups: [Swap(29106, 29110)]) },
        { 29123, new([new Buff(3042, 8)]) },
        { 29130, new([new Buff(3052, 4), new Field(180, 5, 4)], [Next(29469, 5)]) },
        { 41442, new([new Shield(4294, 13, 6), new Mark(1344, 3, 75)]) },
        { 41511, new([new Buff(3051, 8)], [Swap(29106, 41442)]) },

        // MNK
        { 29481, new([new Buff(3170, 10)]) },
        { 29482, new(Followups: [Next(29483)]) },
        { 29484, new([new Shield(3173, 14, 5)]) },
        { 29485, new([new Mark(1343, 2), new Dot(3174, 160, 6)]) },
        { 41509, new([new Buff(2007, 8)]) },

        // DRG
        { 29489, new([new Remove(3176)]) },
        { 29491, new([new Buff(3177, 10), new Buff(4404, 10), new Buff(4302, 10)], [Next(29492), Swap(29486, 41450)]) },
        { 29492, new([new Remove(3177), new Remove(4404), new Remove(4302)]) },
        { 29493, new([new Buff(3176, 10)]) },
        { 29494, new([new Cleanse(true), new Buff(3209, 5, 25), new Buff(3178, 10)], [Next(29495)]) },
        { 29495, new([new Remove(3178)]) },
        { 29496, new([new Mark(3179, 10)]) },
        { 29497, new([new Cleanse(true), new Buff(3180, 4)]) },
        { 29499, new([new Remove(3180), new Shield(3181, 30, 10)]) },
        { 41450, new([new Remove(4302)]) },

        // NIN
        { 29503, new([new Remove(1316)]) },
        { 29507, new([new Buff(1317, 10)]) },
        { 29508, new([new Cleanse(), new Buff(3189, 12), new Regen(6, 12)]) },
        { 29510, new([new Mark(1343, 2), new Buff(3211, 5)]) },
        { 29511, new([new Buff(2010, 20, 5), new Shield(2011, 13, 10)]) },
        { 29512, new([new Shield(3186, 15, 10), new Buff(1342, 5, 25)]) },
        { 29513, new([new Buff(1316, 4)], [Swap(29500, 29503, 4)]) },
        { 29514, new([new Field(120, 5, 10), new Buff(3187, 10)]) },
        { 29707, new([new Mark(1343, 2), new Remove(3211)]) },
        { 41451, new([new Mark(4303, 10)], [Swap(29500, 41452)]) },

        // SAM
        { 29526, new([new Remove(3201)]) },
        { 29527, new([new Remove(3201)]) },
        { 29528, new([new Remove(3201)]) },
        { 29530, new(Followups: [Next(29531)]) },
        { 29532, new([new Buff(3201, 10)]) },
        { 29533, new([new Buff(1240, 4)], [Next(41577)]) },
        { 29535, new([new Mark(1343, 2), new Mark(3202, 4)]) },
        { 29536, new([new Cleanse(), new Buff(3248, 3), new Buff(3203, 10)], [Next(41454)]) },
        { 41454, new([new Remove(3203)], [Next(41455)]) },

        // RPR
        { 29547, new([new Mark(1344, 3, 75), new Buff(4307, 10)], [Swap(29538, 41456)]) },
        { 29548, new([new Mark(1345, 2)]) },
        { 29549, new([new Mark(3206, 8)], [Next(41457, 8)]) },
        { 29550, new([new Buff(2860, 10), new Buff(3207, 5, 25)], [Next(29551)]) },
        { 29551, new([new Remove(2860)]) },
        { 29552, new([new Shield(2861, 20, 10)]) },
        { 29553, new([new Buff(2863, 20, 5), new Mark(3023, 2)]) },
        { 29554, new([new Remove(2863), new Buff(4309, 10)]) },
        { 41456, new([new Remove(4307), new Buff(3204, 15)]) },
        { 41458, new([new Remove(4309)]) },

        // VPR
        { 39161, new(Followups: [Swap(39183, 39174)]) },
        { 39163, new(Followups: [Swap(39183, 39174)]) },
        { 39166, new(Followups: [Next(39167), Swap(39183, 39175)]) },
        { 39167, new(Followups: [Swap(39183, 39176)]) },
        { 39168, new(Followups: [Swap(39183, 39177)]) },
        { 39173, new([new Remove(4094)]) },
        { 39177, new(Followups: [Next(39178)]) },
        { 39184, new([new Buff(4095, 5, 50)]) },
        { 39185, new([new Buff(4096, 4), new Shield(4097, 8, 4)], [Next(39186, 4)]) },
        { 39186, new([new Remove(4096)]) },
        { 39190, new([new Buff(4094, 20), new Mark(4099, 8)]) },

        // BRD
        { 29392, new([new Remove(3137)]) },
        { 29393, new([new Buff(3138, 30), new Buff(3142, 20)]) },
        { 29394, new([new Remove(3142)]) },
        { 29395, new([new Mark(1347, 2), new Buff(3137, 10)], [Swap(29391, 29392)]) },
        { 29399, new([new Mark(1345, 3), new Buff(3137, 10)], [Swap(29391, 29392)]) },
        { 29401, new([new Buff(3144, 30, 25), new Buff(4312, 30)]) },
        { 41467, new([new Remove(4312)]) },

        // MCH
        { 29409, new(Followups: [Next(41470, 8)]) },
        { 29412, new([new Field(320, 5, 10, Action: 29413), new Shield(3156, 12, 6)]) },
        { 29414, new([new Buff(3158, 10)]) },
        { 41469, new([new Buff(3149, 10)]) },

        // DNC
        { 29420, new([new Buff(4314, 10)]) },
        { 29421, new([new Buff(3161, 5)]) },
        { 29422, new([new Buff(3162, 4), new Field(180, 5, 4)], [Next(29423, 5)]) },
        { 29428, new([new Buff(2052, 6)]) },
        { 29432, new([new Mark(3024, 2)]) },
        { 41472, new([new Buff(4314, 10)]) },

        // BLM
        { 29657, new([new Shield(3221, 20, 10)]) },
        { 29662, new([new Buff(3222, 30, 6), new Buff(4317, 60)]) },
        { 41476, new([new Buff(4315, 10)]) },
        { 41478, new([new Buff(4316, 10)]) },
        { 41480, new([new Remove(4317), new Dot(3218, 160, 10)]) },
        { 41481, new([new Remove(4317), new Mark(3219, 2)]) },
        { 41510, new([new Mark(4333, 5), new Mark(1344, 5, 75)]) },

        // SMN
        { 29667, new(Followups: [Next(29668)]) },
        { 29669, new([new Field(120, 5, 8)]) },
        { 29670, new([new Shield(3224, 18, 10)]) },
        { 29673, new([new Buff(3228, 20), new Field(320, 15, 20, Action: 29676)]) },
        { 29678, new([new Buff(3229, 20), new Field(160, 15, 20, 5, 29681)]) },
        { 41482, new([new Remove(4399)]) },
        { 41483, new([new Buff(4399, 10)], [Swap(29664, 41482)]) },
        { 41485, new([new Mark(3179, 10)]) },

        // RDM
        { 29700, new([new Buff(3243, 10)]) },
        { 41486, new(Followups: [Next(41487)]) },
        { 41488, new([new Shield(3234, 7, 6)]) },
        { 41489, new([new Shield(3234, 7, 6)]) },
        { 41490, new([new Shield(3234, 7, 6)]) },
        { 41491, new([new Dot(4319, 120, 8)]) },
        { 41492, new([new Mark(1347, 2)]) },
        { 41493, new([new Mark(1343, 2)]) },
        { 41494, new([new Buff(3093, 10), new Buff(3088, 10)], [Next(41495)]) },
        { 41496, new([new Shield(4320, 8, 5)], [Next(41493)]) },

        // PCT
        { 39191, new(Followups: [Next(39192)]) },
        { 39192, new(Followups: [Next(39193)]) },
        { 39205, new([new Remove(4105), new Buff(4109, 8)]) },
        { 39206, new([new Remove(4106), new Buff(4110, 8), new Buff(4103, 0)]) },
        { 39207, new([new Remove(4107), new Mark(4283, 10)]) },
        { 39208, new([new Remove(4108), new Dot(3065, 160, 8), new Buff(4104, 0)]) },
        { 39210, new([new Buff(4113, 5, 25), new Buff(4324, 10)]) },
        { 39211, new([new Shield(4114, 20, 10)], [Next(39212)]) },
        { 39212, new([new Remove(4114), new Shield(4115, 14, 10)]) },
        { 39213, new([new Buff(4102, 0)]) },
        { 39214, new([new Remove(4102)]) },
        { 39215, new([new Buff(4116, 10), new Buff(4118, 15)], [Next(39216, 15)]) },
        { 39216, new([new Remove(4118), new Buff(4119, 10)]) },
        { 39782, new([new Mark(1347, 2)]) },
        { 39783, new([new Mark(1343, 2)]) },

        // WHM
        { 29225, new([new Remove(3083)]) },
        { 29227, new([new Cleanse(), new Shield(3086, 16, 10)]) },
        { 29228, new([new Mark(3085, 2)]) },
        { 29229, new([new Buff(3088, 10), new Buff(4326, 15, 3), new Buff(3083, 15)], [Swap(29223, 41499, 15, 3), Swap(29224, 29225, 15)]) },
        { 29230, new([new Mark(1343, 2), new Regen(6, 10)]) },

        // SCH
        { 29236, new([new Buff(3092, 10), new Buff(3093, 10), new Buff(3094, 20)]) },
        { 29237, new([new Buff(4402, 20), new Regen(8, 20)]) },
        { 29716, new([new Mark(4283, 10)]) },
        { 41501, new([new Shield(3098, 13, 10)]) },
        { 41502, new([new Cleanse(), new Buff(4327, 15), new Buff(3094, 20)]) },

        // AST
        { 29244, new([new Mark(1344, 3, 75)]) },
        { 29248, new([new Mark(1345, 3)]) },
        { 29253, new(Followups: [Next(29254, 10)]) },
        { 29255, new([new Buff(3105, 15), new Buff(4332, 15), new Mark(3166, 10)], [Next(41508, 15)]) },
        { 41504, new([new Buff(4328, 10)]) },
        { 41505, new([new Mark(4329, 10)]) },
        { 41506, new([new Shield(4330, 10, 5), new Buff(4331, 10)], [Next(41507, 10)]) },
        { 41507, new([new Remove(4331)]) },
        { 41508, new([new Mark(1343, 2)]) },

        // SGE
        { 29257, new(Followups: [Swap(29262, 29263, 15)]) },
        { 29258, new([new Buff(3107, 10)], [Swap(29256, 29257)]) },
        { 29259, new([new Mark(1345, 2)]) },
        { 29260, new([new Shield(3110, 12, 10)], [Next(41658)]) },
        { 29262, new([new Mark(3113, 7)]) },
        { 29263, new([new Mark(3113, 7)]) },
        { 29264, new([new Buff(2871, 0), new Buff(2872, 0)]) },
        { 29266, new([new Field(300, 5, 14), new Buff(3118, 15)], [Next(29267, 15)]) },
        { 29267, new([new Field(300, 5, 14), new Buff(3118, 15)]) },

        // Role
        { 43243, new([new Mark(4476, 10)]) },
        { 43244, new([new Buff(1191, 15)]) },
        { 43246, new([new Buff(1982, 10)]) },
        { 43247, new([new Cleanse(), new Buff(4477, 4), new Buff(3248, 4)]) },
        { 43249, new([new Buff(4478, 12)]) },
        { 43250, new([new Buff(4479, 15)]) },
        { 43254, new([new Mark(4480, 10)]) },
        { 43256, new([new Shield(4481, 20, 10)]) },
        { 43257, new([new Mark(4482, 10)]) },
        { 43291, new([new Mark(4476, 10)]) },
    }.ToFrozenDictionary();
}
