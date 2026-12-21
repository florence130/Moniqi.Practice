namespace Moniqi.Desktop
{
    // A live pull and an edit for the next pull can coexist while the client polls.
    internal sealed class PracticeSeedSelection
    {
        private bool edited, remember;
        private int submitted;
        private int? confirmedAt;
        internal string Request { get; private set; } = "";
        internal bool Waiting => submitted != 0;

        internal void CancelRequest()
        {
            submitted = 0;
            confirmedAt = null;
            remember = false;
        }

        internal void Edit(bool pending)
        {
            edited = pending;
            CancelRequest();
        }

        internal (bool Pending, int Value) Resolve(int live, bool fixedMode, string text)
        {
            int.TryParse(text, out int value);
            if (edited || fixedMode && value != live) return (true, value);
            return (false, live);
        }

        internal void Submitted(string request, int seed, bool fixedMode)
        {
            Request = request;
            submitted = seed;
            confirmedAt = null;
            remember = fixedMode;
            edited = false;
        }

        internal int? Observe(string status, int live, int statusResponses = 0)
        {
            if (!Waiting) return null;
            if (status == "completed" && live != submitted)
            {
                // A receipt may precede the status poll. A newer, different pull
                // supersedes the request and must not leave the lock disabled.
                confirmedAt ??= statusResponses;
                if (confirmedAt == statusResponses) return null;
            }
            else if (status != "completed" && status != "failed" && status != "rejected" && status != "unknown") return null;
            var update = status == "completed" && live == submitted && remember ? (int?)submitted : null;
            CancelRequest();
            return update;
        }
    }
}
