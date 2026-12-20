using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Moniqi.Desktop
{
    internal sealed class UpdateMessage
    {
        public string Version { get; set; }
        public long Revision { get; set; }
        public string Tag { get; set; }
        public string Notes { get; set; }
        public long FirstSeen { get; set; }
        public bool Read { get; set; }
        public long RemindAt { get; set; }

        internal bool Due(long now) => RemindAt > 0 ? RemindAt <= now : !Read;

        internal static UpdateMessage From(UpdateInspection inspection, GitHubReleaseNews.Publication publication,
            string bundledVersion, string installedVersion)
        {
            var offer = inspection?.Offer ?? inspection?.ManualDownload;
            var version = offer == null ? null : UpdateInspection.Number(offer.version).ToString();
            if (publication != null && version == null &&
                UpdateInspection.Number(publication.Version) > UpdateInspection.Number(bundledVersion) &&
                UpdateInspection.Number(publication.Version) > UpdateInspection.Number(installedVersion))
                version = publication.Version;
            if (version == null) return null;
            var matching = publication?.Version == version;
            var notes = GitHubReleaseNews.Preview(offer?.updateNotes);
            return new UpdateMessage
            {
                Version = version, Revision = offer?.revision ?? 0,
                Tag = matching ? publication.tag_name : GitHubReleaseNews.PackageTag(offer),
                Notes = notes.Length > 0 ? notes : matching ? publication.body : null,
                FirstSeen = DateTime.UtcNow.Ticks
            };
        }
    }

    // Only display data is persisted. A saved message can never supply an installer or a download URL.
    internal sealed class UpdateInbox
    {
        private readonly string file;
        private readonly string mutexName;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 65536 };
        private readonly List<UpdateMessage> items = new List<UpdateMessage>();
        internal IEnumerable<UpdateMessage> History => items;

        internal UpdateInbox(string directory, string source)
        {
            string key;
            using (var hash = SHA256.Create())
                key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(source.Trim().TrimEnd('/'))), 0, 12).Replace("-", "");
            file = Path.Combine(directory, "updates-" + key + ".json");
            mutexName = @"Local\TataruHelper.News." + key;
            Load();
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length > 65536) return;
                var stored = json.Deserialize<List<UpdateMessage>>(File.ReadAllText(file));
                if (stored == null) return;
                items.Clear();
                items.AddRange(stored.Where(m => m != null && System.Version.TryParse(m.Version, out _) &&
                    m.FirstSeen > 0 && m.FirstSeen <= DateTime.MaxValue.Ticks && (m.Notes?.Length ?? 0) <= 240 &&
                    m.RemindAt >= 0 && m.RemindAt <= DateTime.MaxValue.Ticks && (m.Tag?.Length ?? 0) <= 32).Take(8));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                e is ArgumentException || e is InvalidOperationException || e is FormatException || e is OverflowException) { }
        }

        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, json.Serialize(items));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { File.Delete(temp); }
        }

        // Multiple console windows share the read flag and the next reminder time.
        private bool Change(Func<bool> edit)
        {
            using (var gate = new Mutex(false, mutexName))
            {
                try { if (!gate.WaitOne(150)) return false; }
                catch (AbandonedMutexException) { }
                try
                {
                    Load();
                    if (!edit()) return false;
                    try { Save(); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    return true;
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        internal UpdateMessage Record(UpdateMessage message)
        {
            if (message == null) return null;
            Change(() =>
            {
                var previous = items.FirstOrDefault(x => x.Version == message.Version);
                if (previous != null)
                {
                    message.Tag = message.Tag ?? previous.Tag;
                    if (string.IsNullOrWhiteSpace(message.Notes)) message.Notes = previous.Notes;
                    // GitHub and the game-specific manifest can arrive in either order.
                    // One version owns the read state, even when its package becomes available later.
                    message.Revision = Math.Max(message.Revision, previous.Revision);
                    message.Read = previous.Read;
                    message.RemindAt = previous.RemindAt;
                    message.FirstSeen = previous.FirstSeen;
                    if (message.Revision == previous.Revision && message.Tag == previous.Tag &&
                        message.Notes == previous.Notes) return false;
                    items.Remove(previous);
                }
                items.Insert(0, message);
                if (items.Count > 8) items.RemoveRange(8, items.Count - 8);
                return true;
            });
            return items.FirstOrDefault(m => m.Version == message.Version) ?? message;
        }

        internal bool Acknowledge(UpdateMessage message, bool automatic, long now, long remindAt = 0)
        {
            if (message == null) return false;
            return Change(() =>
            {
                var stored = items.FirstOrDefault(m => m.Version == message.Version);
                if (stored == null) return false;
                bool show = !automatic || stored.Due(now);
                if (show)
                {
                    stored.Read = true;
                    stored.RemindAt = remindAt;
                }
                message.Read = stored.Read;
                message.RemindAt = stored.RemindAt;
                return show;
            });
        }
    }
}
