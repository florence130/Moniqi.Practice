#nullable enable
using System;

namespace AnoMech.Core.Combat;

// Earn decisions on the encounter clock so low display frame rates do not slow down party actions.
internal sealed class PartyDecisionBudget(int perFrame)
{
    private const float ReferenceFrames = 30f;
    private const int MaxCreditFrames = 4;
    private readonly int minimum = perFrame > 0 ? perFrame : throw new ArgumentOutOfRangeException(nameof(perFrame));
    private float credit;
    private float lastTime = float.NaN;

    internal bool Limited => minimum != int.MaxValue;
    internal bool MustRun => Limited && credit >= 2f * minimum;
    internal int Accrue(float now)
    {
        if (!Limited) return int.MaxValue;
        if (float.IsFinite(lastTime) && now > lastTime)
            credit = MathF.Min(credit + (now - lastTime) * ReferenceFrames * minimum, MaxCreditFrames * (float)minimum);
        lastTime = now;
        return Math.Max(minimum, (int)credit);
    }

    // A decision frame spends its full allowance, including unused seats. Skipped frames keep their credit.
    internal void Spend(int allowance)
    {
        if (Limited) credit = MathF.Max(0, credit - allowance);
    }
}
