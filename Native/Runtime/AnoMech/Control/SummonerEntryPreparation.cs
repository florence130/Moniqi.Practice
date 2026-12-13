#nullable enable
using System;

namespace AnoMech.Control;

// Prepare a real inn pet once. A successful action request precedes Buddy registration.
internal sealed class SummonerEntryPreparation(DateTime started)
{
    private bool requested;
    private bool entered;

    internal bool Advance(DateTime now, bool samePlayerInInn, Func<bool> registered, Func<bool> entryReady,
        Action summon, Action enter)
    {
        if (entered) return true;
        if (!samePlayerInInn) throw new InvalidOperationException("角色、职业或场地已改变，请重新进入练习。");
        if (now - started >= TimeSpan.FromSeconds(10))
            throw new InvalidOperationException("宝石兽或进场条件尚未就绪。请在旅馆确认宠物栏出现宝石兽，再点击进入场地。");
        if (!entryReady()) return false;
        if (registered()) { entered = true; enter(); return true; }
        if (!requested) { requested = true; summon(); }
        return false;
    }
}
