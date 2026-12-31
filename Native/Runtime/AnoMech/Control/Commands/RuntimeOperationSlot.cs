#nullable enable
using System;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

// The framework thread owns one operation. A late native reply only has a
// reference to its own pending request and cannot complete the next one.
internal sealed class RuntimeOperationSlot(Func<long>? milliseconds = null)
{
    private readonly Func<long> clock = milliseconds ?? (() => Environment.TickCount64);
    private Pending? current;

    internal bool Busy => current != null;

    internal void Begin(Action<ControlOutcome> completed, Func<bool> ready, Action<Pending> submit, int timeoutSeconds = 20)
    {
        if (Busy) throw new InvalidOperationException("Another runtime operation is still executing.");
        var operation = new Pending(completed, ready, clock() + timeoutSeconds * 1000L);
        current = operation;
        try
        {
            submit(operation);
        }
        catch
        {
            current = null;
            operation.Retire();
            throw;
        }
    }

    internal void Tick()
    {
        if (current is not { } operation) return;
        if (operation.Poll(clock()) is not { } outcome) return;
        // A completion may immediately submit the next stage of the same command.
        current = null;
        try
        {
            operation.Retire();
        }
        catch (Exception error)
        {
            outcome = new(false, error.Message);
        }
        operation.Completed(outcome);
    }

    internal sealed class Pending(Action<ControlOutcome> completed, Func<bool> ready, long deadline)
    {
        private ControlOutcome? result;
        private bool retired;
        internal Action<ControlOutcome> Completed { get; } = completed;
        internal Func<bool>? Prepare { private get; set; }
        internal Action? OnRetire { private get; set; }

        internal void Respond(ControlOutcome outcome) => TryRespond(outcome);

        internal bool TryRespond(ControlOutcome outcome)
        {
            if (retired || result != null) return false;
            result = outcome;
            return true;
        }

        internal ControlOutcome? Poll(long now)
        {
            try
            {
                if (Prepare?.Invoke() == true) Prepare = null;
                if (result != null && (!result.Succeeded || ready())) return result;
                return now >= deadline ? new(false, PracticeFault.CommandTimeout.Message) : null;
            }
            catch (Exception error)
            {
                return new(false, error.Message);
            }
        }

        internal void Retire()
        {
            retired = true;
            Prepare = null;
            var cleanup = OnRetire;
            OnRetire = null;
            cleanup?.Invoke();
        }
    }
}
