#nullable enable
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Control;

// Warm only the shared code that dominates the first release. Never invoke a
// combat method, instantiate an actor or wait for this work on the frame thread.
internal static class OpeningCodePreparation
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private static readonly Lazy<Task<Exception?>> scheduled = new(() => Task.Run(Prepare));

    internal static Task<Exception?> Start() => scheduled.Value;

    private static Exception? Prepare()
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled) return null;
        try
        {
            Type[] owners = [typeof(CombatJobModelBridge), typeof(ClientCombatRuntime), typeof(CombatJobActionPolicy),
                typeof(PartyCombatController), typeof(DragonsongPartyCombat), typeof(OwnedWorldCombatTransport), typeof(EnemyActionHandler),
                typeof(SimEnemy), typeof(SimCharacter)];
            foreach (var owner in owners)
            {
                PrepareDeclared(owner);
                foreach (var nested in owner.GetNestedTypes(Declared))
                    if (!nested.IsDefined(typeof(CompilerGeneratedAttribute), false)) PrepareDeclared(nested);
            }
            return null;
        }
        catch (Exception error) { return error; } // The runtime still compiles on demand.
    }

    private static void PrepareDeclared(Type owner)
    {
        foreach (var method in owner.GetMethods(Declared))
        {
            if (method.IsAbstract || method.IsSpecialName || method.ContainsGenericParameters ||
                (method.Attributes & MethodAttributes.PinvokeImpl) != 0 ||
                (method.MethodImplementationFlags & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL) continue;
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }
    }
}
