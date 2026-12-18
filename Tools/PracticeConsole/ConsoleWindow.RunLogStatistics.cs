using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private const int LogHistoryLimit = 256;
        private readonly List<LogSample> logHistory = new List<LogSample>();
        private bool historyLoaded, memoryOnly;
        private string lastSampleId;

        // Fixed-size anonymous records. No raw identifiers, seat numbers, text or events.
        private sealed class LogSample
        {
            internal Guid Id, Group;
            internal float Seconds;
            internal readonly Dictionary<int, long> Damage = new Dictionary<int, long>();
        }

        private static Guid LogKey(params string[] fields)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer, Encoding.UTF8, true);
            foreach (var field in fields) writer.Write(field);
            using var sha = SHA256.Create();
            return new Guid(sha.ComputeHash(buffer.ToArray()).Take(16).ToArray());
        }

        private static Guid LogGroup(LastRunSnapshot run) => LogKey(run.duty, run.startPhase, run.phase, run.outcome);
        private static bool KnownLogJob(int job) => job >= 19 && job <= 42 && !string.IsNullOrEmpty(JobName(job));
        private static int LogJob(LastRunRow row) => row.player ? -row.job : row.job;
        private static bool ValidSeconds(float seconds) => seconds > 0 && !float.IsInfinity(seconds);
        private static bool CompleteLogRun(LastRunSnapshot run) => run != null &&
            Guid.TryParseExact(run.runId, "N", out _) && !string.IsNullOrWhiteSpace(run.duty) &&
            !string.IsNullOrWhiteSpace(run.startPhase) && !string.IsNullOrWhiteSpace(run.phase) && ValidSeconds(run.seconds) &&
            (run.outcome is "clear" or "wipe" or "failed" or "enrage") &&
            run.rows?.Length == Seats.Length && run.rows.All(r => r != null && r.role >= 0 &&
                r.role < Seats.Length && r.damage >= 0) && run.rows.Select(r => r.role).Distinct().Count() == Seats.Length;

        private static string LogHistoryPath => Path.Combine(EnvironmentInstaller.DataPath, "logs-history-v1.bin");

        private void LoadLogHistory()
        {
            historyLoaded = true;
            try
            {
                using var file = File.OpenRead(LogHistoryPath);
                const int size = 16 + 16 + 4 + 8 * 9;
                if (file.Length < 32 || file.Length > 32 + size * LogHistoryLimit || (file.Length - 32) % size != 0)
                    throw new InvalidDataException();
                using var input = new BinaryReader(file);
                var data = input.ReadBytes((int)file.Length - 32);
                using var sha = SHA256.Create();
                if (!sha.ComputeHash(data).SequenceEqual(input.ReadBytes(32))) throw new InvalidDataException();
                using var reader = new BinaryReader(new MemoryStream(data));
                var ids = new HashSet<Guid>();
                for (int offset = 0; offset < data.Length; offset += size)
                {
                    var sample = new LogSample { Id = new Guid(reader.ReadBytes(16)), Group = new Guid(reader.ReadBytes(16)),
                        Seconds = reader.ReadSingle() };
                    if (!ids.Add(sample.Id) || !ValidSeconds(sample.Seconds)) throw new InvalidDataException();
                    for (int i = 0; i < 8; ++i)
                    {
                        int key = reader.ReadSByte();
                        long damage = reader.ReadInt64();
                        if (key == 0 && damage == 0) continue;
                        if (!KnownLogJob(Math.Abs(key)) || damage < 0 || sample.Damage.ContainsKey(key)) throw new InvalidDataException();
                        sample.Damage.Add(key, damage);
                    }
                    logHistory.Add(sample);
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception)
            {
                // Leave unreadable files untouched. Never rate from a partially read history.
                logHistory.Clear();
                memoryOnly = true;
            }
        }

        private void SaveLogHistory()
        {
            if (memoryOnly) return;
            string temp = null;
            try
            {
                using var data = new MemoryStream();
                using var writer = new BinaryWriter(data, Encoding.UTF8, true);
                foreach (var sample in logHistory)
                {
                    writer.Write(sample.Id.ToByteArray());
                    writer.Write(sample.Group.ToByteArray());
                    writer.Write(sample.Seconds);
                    foreach (var pair in sample.Damage.OrderBy(x => x.Key))
                    {
                        writer.Write((sbyte)pair.Key);
                        writer.Write(pair.Value);
                    }
                    for (int i = sample.Damage.Count; i < 8; ++i) { writer.Write((byte)0); writer.Write(0L); }
                }
                using var sha = SHA256.Create();
                var bytes = data.ToArray();
                var path = LogHistoryPath;
                Directory.CreateDirectory(EnvironmentInstaller.DataPath);
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temp, bytes.Concat(sha.ComputeHash(bytes)).ToArray());
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                temp = null;
            }
            catch (Exception) { memoryOnly = true; }
            finally
            {
                if (temp != null) try { File.Delete(temp); } catch (Exception) { }
            }
        }

        private void RememberLogRun(LastRunSnapshot run)
        {
            if (run == null || lastSampleId == run.runId || !CompleteLogRun(run)) return;
            if (!historyLoaded) LoadLogHistory();
            lastSampleId = run.runId;
            var id = LogKey(run.runId);
            if (logHistory.Any(p => p.Id == id)) return;
            var sample = new LogSample { Id = id, Group = LogGroup(run), Seconds = run.seconds };
            foreach (var group in run.rows.Where(r => KnownLogJob(r.job)).GroupBy(LogJob))
                if (group.Count() == 1) sample.Damage.Add(group.Key, group.First().damage);
            if (sample.Damage.Count == 0) return;
            logHistory.Add(sample);
            if (logHistory.Count > LogHistoryLimit) logHistory.RemoveAt(0);
            SaveLogHistory();
        }

        private string LogRating(LastRunRow row)
        {
            if (!historyLoaded) LoadLogHistory();
            var run = displayedRun;
            if (row == null) return "Logs · 缺少该席结算";
            if (!ValidSeconds(run.seconds)) return "Logs · 无有效战斗时长";
            var dps = row.damage / (double)run.seconds;
            var current = $"Logs · DPS {dps:N0} · ";
            if (!KnownLogJob(row.job)) return current + "职业未知";
            var result = run.outcome switch
            {
                "clear" => "通关", "wipe" => "团灭", "failed" => "机制失败", "enrage" => "狂暴", _ => null
            };
            if (result == null) return current + "中止或结局未知，不评级";
            if (string.IsNullOrWhiteSpace(run.startPhase)) return current + "缺少起始阶段，不评级";
            if (!CompleteLogRun(run)) return current + "结算信息不全";
            var id = LogKey(run.runId);
            var group = LogGroup(run);
            var job = LogJob(row);
            var samples = logHistory.Where(p => p.Id != id && p.Group == group && p.Damage.ContainsKey(job) &&
                Math.Abs((double)p.Seconds - run.seconds) <= run.seconds * 0.05)
                .Select(p => p.Damage[job] / (double)p.Seconds).OrderBy(x => x).ToArray();
            int n = samples.Length;
            if (n == 0) return current + result + " · 暂无可比历史";
            if (n < 5)
            {
                var median = (samples[(n - 1) / 2] + samples[n / 2]) / 2;
                return $"Logs · 较本地中位数 {dps - median:+#,##0;-#,##0;0} DPS · {result} {n} 局";
            }
            var rank = 100.0 * (samples.Count(x => x < dps) + 0.5 * samples.Count(x => x == dps)) / n;
            return $"Logs · 本地 P{rank:0.#} · {result} {n} 局";
        }
    }
}
