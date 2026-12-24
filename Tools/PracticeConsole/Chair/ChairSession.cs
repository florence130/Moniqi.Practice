using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    // Called on the dispatcher. Only the worker accesses an active engine. While it
    // runs, retain just the newest snapshot: the feed already contains a rolling log.
    internal sealed class ChairSession
    {
        private readonly Action<ChairEngine.Frame> publish;
        private readonly Action failed;
        private ChairEngine engine;
        private RuntimeSnapshot pending;
        private DateTimeOffset received;
        private bool working;
        private int revision;
        private string key;
        private float clock;
        private int last;

        internal ChairSession(Action<ChairEngine.Frame> publish, Action failed)
        {
            this.publish = publish; this.failed = failed;
        }

        internal void Clear(bool pause = false)
        {
            revision++;
            pending = null;
            if (!pause) { key = null; engine = null; }
        }

        internal void Post(string run, ChairProfile profile, IDictionary<string, string> options,
            RuntimeSnapshot snapshot, int seat, DateTimeOffset now, int resumeAfter)
        {
            float seconds = snapshot.cues?.seconds ?? snapshot.elapsed;
            if (key != run || seconds + .01f < clock || snapshot.raidboss.last < last)
            {
                Clear();
                engine = new ChairEngine(profile, seat, options);
                engine.ResumeAfter(resumeAfter);
                key = run;
            }
            clock = seconds; last = snapshot.raidboss.last;
            pending = snapshot; received = now;
            if (!working) _ = Process();
        }

        private async Task Process()
        {
            working = true;
            try
            {
                while (pending != null)
                {
                    var input = pending; pending = null;
                    var instance = engine;
                    var at = received;
                    int stamp = revision;
                    ChairEngine.Frame frame;
                    try
                    {
                        frame = await Task.Run(() =>
                        {
                            instance.Observe(input, at);
                            return instance.Capture();
                        });
                    }
                    catch (Exception)
                    {
                        if (stamp == revision) { Clear(); failed(); }
                        continue;
                    }
                    if (stamp == revision) publish(frame);
                }
            }
            finally { working = false; }
        }
    }
}
