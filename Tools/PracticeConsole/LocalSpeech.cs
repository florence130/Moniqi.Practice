using System;
using System.Linq;
using System.Speech.Synthesis;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    // The existing callout queue owns priority and expiry. Never queue a second
    // utterance inside SAPI, where it could play after a pause or a new pull.
    internal sealed class LocalSpeech : IDisposable
    {
        internal sealed class MissingVoiceException : InvalidOperationException { }
        private SpeechSynthesizer voice;
        private Prompt active;
        private string voiceName;
        private TaskCompletionSource<string> completion;

        private SpeechSynthesizer Voice
        {
            get
            {
                if (voice != null) return voice;
                var candidate = new SpeechSynthesizer();
                try
                {
                    var chinese = candidate.GetInstalledVoices()
                        .Where(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "zh")
                        .OrderByDescending(v => v.VoiceInfo.Culture.Name == "zh-CN")
                        .FirstOrDefault();
                    if (chinese == null) throw new MissingVoiceException();
                    voiceName = chinese.VoiceInfo.Name;
                    candidate.SelectVoice(voiceName);
                    candidate.SpeakCompleted += Completed;
                    return voice = candidate;
                }
                catch { candidate.Dispose(); throw; }
            }
        }

        internal Task<string> Speak(string text)
        {
            var engine = Voice;
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            completion = result;
            active = new Prompt(text, SynthesisTextFormat.Text);
            try { engine.SpeakAsync(active); }
            catch { Dispose(); throw; }
            return result.Task;
        }

        private void Completed(object sender, SpeakCompletedEventArgs e)
        {
            if (e.Prompt != active) return;
            var result = completion;
            active = null;
            completion = null;
            if (e.Cancelled) result.TrySetCanceled();
            else if (e.Error != null) result.TrySetException(e.Error);
            else result.TrySetResult(voiceName);
        }

        public void Dispose()
        {
            if (voice == null) return;
            var previous = voice;
            voice = null;
            previous.SpeakCompleted -= Completed;
            active = null;
            completion?.TrySetCanceled();
            completion = null;
            try
            {
                using (previous) previous.SpeakAsyncCancelAll();
            }
            catch (Exception e) when (e is InvalidOperationException || e is System.Runtime.InteropServices.COMException)
            {
                // A disconnected output device must not interrupt a pause or prevent window close.
            }
        }
    }
}
