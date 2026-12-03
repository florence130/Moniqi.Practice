using System;

namespace AnoMech.Core.Native.Implementations;

internal enum NativeRestoreDisposition { Verified, WaitContained, StopContained }

internal static class NativeRestoreWait
{
    internal const double LoadingSeconds = 60;
    internal const double VerificationSeconds = 3;

    internal static NativeRestoreDisposition Evaluate(bool blocked, bool nativeLoadPending, bool mustStop,
        bool mayRetry, double elapsed)
    {
        if (!blocked) return NativeRestoreDisposition.Verified;
        if (mustStop || !mayRetry || !double.IsFinite(elapsed) || elapsed < 0)
            return NativeRestoreDisposition.StopContained;
        return elapsed < (nativeLoadPending ? LoadingSeconds : VerificationSeconds)
            ? NativeRestoreDisposition.WaitContained : NativeRestoreDisposition.StopContained;
    }
}
