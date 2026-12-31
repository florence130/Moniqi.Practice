#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace AnoMech.Core;

// Restoration runs synchronously while the native handles are still valid. Collect failures so
// a bad subscriber or disposable cannot prevent the remaining owners from restoring their state.
internal sealed class CleanupSteps
{
    private List<Exception>? failures;

    internal bool Run(Action step, [CallerArgumentExpression(nameof(step))] string name = "")
    {
        try
        {
            step();
            return true;
        }
        catch (Exception error)
        {
            (failures ??= []).Add(new InvalidOperationException($"Cleanup failed in {name}.", error));
            return false;
        }
    }

    internal void Release(IDisposable? resource, [CallerArgumentExpression(nameof(resource))] string name = "")
    {
        if (resource != null) Run(resource.Dispose, name);
    }

    internal void Notify(Action? handlers)
    {
        if (handlers == null) return;
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            Run(handler, handler.Method.Name);
    }

    internal void Notify<T>(Action<T>? handlers, T value)
    {
        if (handlers == null) return;
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            Run(() => handler(value), handler.Method.Name);
    }

    internal void ThrowIfFailed()
    {
        if (failures is null) return;
        if (failures is [{ InnerException: { } only }])
            ExceptionDispatchInfo.Throw(only);
        throw new AggregateException(failures);
    }

    internal void ReportFailures(Action<Exception> report)
    {
        if (failures == null) return;
        foreach (var failure in failures) report(failure);
    }
}
