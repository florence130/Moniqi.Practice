using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnoMech.Cn;

internal enum PracticeControlAction { Observe = 1, Enter = 2, Run = 3, Reset = 4, Leave = 5 }
internal sealed record PracticeControlCommand(int Schema, int Pid, long ProcessStartUtcTicks,
    DateTimeOffset IssuedUtc, DateTimeOffset ExpiresUtc, Guid Nonce, string Action);
internal sealed record PracticeControlReceipt(int Schema, int Pid, long ProcessStartUtcTicks,
    Guid Nonce, string Action, string Status, string Message, DateTimeOffset Utc);
internal sealed record AcceptedControl(PracticeControlCommand Command, PracticeControlAction Action);

// Local intent transport only. This does not establish isolation, issue a world permit,
// or call native code. The owning plugin invokes its existing gates on Framework.
internal sealed class ExternalControl
{
    internal const string InboxName = "practice-control-command.json";
    internal const string ReceiptName = "practice-control-receipt.json";
    internal const string LedgerName = "practice-control-ledger.jsonl";
    internal const int MaxCommandBytes = 2048;
    private const int MaxLedgerBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private readonly string directory;
    private readonly int pid;
    private readonly long startTicks;
    private readonly Action<object> record;
    private readonly HashSet<Guid> consumed = new();
    private bool loaded;
    private string? blocked;
    private AcceptedControl? active;
    internal string LastDiagnostic { get; private set; } = "本地命令收件箱等待指令；不代表已隔离或已获地图许可。";

    internal ExternalControl(string configDirectory, int pid, long startTicks, Action<object> record)
    { directory = configDirectory; this.pid = pid; this.startTicks = startTicks; this.record = record; }

    internal AcceptedControl? Poll(DateTimeOffset utcNow, bool busy)
    {
        if (active != null || blocked != null) return null;
        PracticeControlCommand? command = null;
        bool ownsInbox = false;
        try
        {
            LoadLedger();
            string path = Path.Combine(directory, InboxName);
            if (!File.Exists(path)) return null;
            byte[] bytes;
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                ownsInbox = true;
                if (input.Length > MaxCommandBytes) throw new InvalidDataException("命令文件超过 2048 字节。");
                bytes = new byte[(int)input.Length]; input.ReadExactly(bytes);
            }
            command = Parse(bytes);
            Validate(command, pid, startTicks, utcNow);
            if (consumed.Contains(command.Nonce)) throw new InvalidDataException("此 nonce 已消费，禁止重放。");
            // Flush consumption before removing the inbox, enqueueing, or entering any game code.
            Append(command, "consumed", "Command will never be automatically retried.");
            consumed.Add(command.Nonce);
            File.Delete(path);
            ownsInbox = false;
            if (busy) throw new InvalidDataException("已有手动命令或地图事务正在处理；本命令已消费，未执行。");
            var accepted = new AcceptedControl(command, Enum.Parse<PracticeControlAction>(command.Action, true));
            Append(command, "queued", "Queued for the existing Framework command path.");
            Receipt(command, "queued", "已持久消费，等待当前 Framework 执行。");
            active = accepted;
            return accepted;
        }
        catch (Exception ex)
        {
            LastDiagnostic = "本地命令拒绝：" + ex.Message;
            // Publishers never replace an existing inbox. Release this rejected slot only;
            // after successful consumption a newer publisher may already own the filename.
            if (ownsInbox)
            {
                try { File.Delete(Path.Combine(directory, InboxName)); }
                catch (Exception cleanup) { LastDiagnostic += " 收件箱未清理：" + cleanup.Message; }
            }
            if (command != null)
            {
                try { Receipt(command, "error", LastDiagnostic); } catch { /* Fail closed: no command returned. */ }
            }
            record(new { Kind = "external_control_rejected", Utc = utcNow, Nonce = command?.Nonce, Message = LastDiagnostic });
            return null;
        }
    }

    internal void Begin(AcceptedControl accepted)
    {
        if (!ReferenceEquals(active, accepted)) throw new InvalidOperationException("No matching consumed command.");
        Append(accepted.Command, "executing", "Existing plugin safety checks will run next.");
        Receipt(accepted.Command, "executing", "正在执行现有插件命令及其全部安全检查。");
        // Slow storage must not extend the command's short validity window.
        Validate(accepted.Command, pid, startTicks, DateTimeOffset.UtcNow);
    }

    internal void Complete(AcceptedControl accepted, bool succeeded, string detail)
    {
        try
        {
            string status = succeeded ? "executed" : "error";
            Append(accepted.Command, status, detail);
            Receipt(accepted.Command, status, detail);
        }
        catch (Exception ex)
        {
            LastDiagnostic = "命令已消费，完成回执写入失败；不得自动重试：" + ex.Message;
            record(new { Kind = "external_control_completion_unknown", Utc = DateTimeOffset.UtcNow, accepted.Command.Nonce, Message = LastDiagnostic });
        }
        finally { active = null; }
    }

    internal static PracticeControlCommand Parse(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("命令必须为 JSON 对象。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
            if (!names.Add(property.Name)) throw new InvalidDataException("命令含重复字段。");
        string[] expected = ["Schema", "Pid", "ProcessStartUtcTicks", "IssuedUtc", "ExpiresUtc", "Nonce", "Action"];
        if (names.Count != expected.Length || expected.Any(name => !names.Contains(name)))
            throw new InvalidDataException("命令字段不符合固定 schema。");
        return JsonSerializer.Deserialize<PracticeControlCommand>(bytes, Json) ?? throw new InvalidDataException("空命令。");
    }

    internal static void Validate(PracticeControlCommand command, int pid, long startTicks, DateTimeOffset now)
    {
        if (command.Schema != 1) throw new InvalidDataException("不支持的 schema。");
        if (command.Pid != pid || command.ProcessStartUtcTicks != startTicks || pid <= 0 || startTicks <= 0)
            throw new InvalidDataException("PID 或进程创建时间不匹配。");
        if (command.Nonce == Guid.Empty) throw new InvalidDataException("nonce 必须为非空 GUID。");
        if (command.IssuedUtc.Offset != TimeSpan.Zero || command.ExpiresUtc.Offset != TimeSpan.Zero ||
            command.IssuedUtc > now || command.ExpiresUtc <= now || command.ExpiresUtc <= command.IssuedUtc ||
            command.ExpiresUtc - command.IssuedUtc > TimeSpan.FromMinutes(2))
            throw new InvalidDataException("命令过期、来自未来或有效期超过两分钟；必须使用 UTC。");
        if (command.Action is not ("observe" or "enter" or "run" or "reset" or "leave"))
            throw new InvalidDataException("动作只允许 observe、enter、run、reset、leave。");
    }

    private void LoadLedger()
    {
        if (blocked != null) throw new InvalidDataException(blocked);
        if (loaded) return;
        try
        {
            foreach (var entry in ReadLedger(Path.Combine(directory, LedgerName), false))
            {
                if (entry.Schema != 1 || entry.Nonce == Guid.Empty) throw new InvalidDataException("本地命令账本损坏。");
                if (entry.Pid == pid && entry.ProcessStartUtcTicks == startTicks) consumed.Add(entry.Nonce);
            }
            loaded = true;
        }
        catch (Exception ex) { blocked = "命令账本不可用：" + ex.Message; throw new InvalidDataException(blocked, ex); }
    }

    private void Append(PracticeControlCommand command, string status, string detail)
    {
        if (blocked != null) throw new InvalidDataException(blocked);
        var entry = MakeReceipt(command, status, StoreMessage(command.Nonce, detail));
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry) + "\n");
        try
        {
            Directory.CreateDirectory(directory);
            var mainPath = Path.Combine(directory, LedgerName);
            var paths = LedgerPaths(mainPath);
            var appendPath = paths.Length == 0 ? mainPath : paths[^1];
            if (File.Exists(appendPath) && new FileInfo(appendPath).Length + bytes.Length > MaxLedgerBytes)
                appendPath = mainPath + "." + paths.Length.ToString("D6");
            using var output = new FileStream(appendPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            output.Seek(0, SeekOrigin.End); output.Write(bytes); output.Flush(true);
        }
        catch (Exception ex) { blocked = "命令账本写入失败；本实例停止接收命令：" + ex.Message; throw new InvalidDataException(blocked, ex); }
        record(new { Kind = "external_control_lifecycle", Entry = entry });
    }

    private PracticeControlReceipt MakeReceipt(PracticeControlCommand command, string status, string detail) =>
        new(1, pid, startTicks, command.Nonce, command.Action, status, detail, DateTimeOffset.UtcNow);

    private void Receipt(PracticeControlCommand command, string status, string detail)
    {
        AtomicWrite(Path.Combine(directory, ReceiptName), JsonSerializer.SerializeToUtf8Bytes(MakeReceipt(command, status, StoreMessage(command.Nonce, detail))), true);
        LastDiagnostic = $"本地命令 {command.Action} / {status}：{(detail.Length > 512 ? "详细结果已持久保存。" : detail)}";
    }

    private const string PayloadPrefix = "@practice-payload-v1:";
    private const int MaxPayloadBytes = 32 * 1024 * 1024;
    private string StoreMessage(Guid nonce, string detail)
    {
        var bytes = Encoding.UTF8.GetBytes(detail);
        if (bytes.Length <= 8192 && !detail.StartsWith(PayloadPrefix, StringComparison.Ordinal)) return detail;
        if (bytes.Length > MaxPayloadBytes) throw new InvalidDataException("Control payload exceeds 32 MiB.");
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var folder = Path.Combine(directory, "practice-control-payloads");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, nonce.ToString("N") + "-" + hash + ".utf8");
        if (File.Exists(path))
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("Existing control payload differs.");
        }
        else AtomicWrite(path, bytes, false);
        return PayloadPrefix + nonce.ToString("N") + ":" + hash;
    }

    internal static PracticeControlReceipt ResolvePayload(string ledgerPath, PracticeControlReceipt receipt)
    {
        if (!receipt.Message.StartsWith(PayloadPrefix, StringComparison.Ordinal)) return receipt;
        var fields = receipt.Message[PayloadPrefix.Length..].Split(':');
        if (fields.Length != 2 || fields[0] != receipt.Nonce.ToString("N") || fields[1].Length != 64
            || fields[1].Any(c => !char.IsAsciiHexDigit(c))) throw new InvalidDataException("Invalid control payload reference.");
        var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ledgerPath))!, "practice-control-payloads", fields[0] + "-" + fields[1] + ".utf8");
        if (!File.Exists(path)) throw new InvalidDataException("Referenced control payload is missing.");
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > MaxPayloadBytes) throw new InvalidDataException("Control payload exceeds bound.");
        var bytes = new byte[(int)input.Length]; input.ReadExactly(bytes);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != fields[1]) throw new InvalidDataException("Control payload SHA256 mismatch.");
        return receipt with { Message = new UTF8Encoding(false, true).GetString(bytes) };
    }

    internal static string[] LedgerPaths(string mainPath)
    {
        var full = Path.GetFullPath(mainPath);
        var folder = Path.GetDirectoryName(full)!;
        if (!Directory.Exists(folder)) return [];
        var segments = Directory.GetFiles(folder, Path.GetFileName(full) + ".*").Where(x => x.StartsWith(full + ".", StringComparison.Ordinal)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (!File.Exists(full))
        {
            if (segments.Length != 0) throw new InvalidDataException("Control ledger base is missing.");
            return [];
        }
        for (var i = 0; i < segments.Length; i++)
            if (segments[i] != full + "." + (i + 1).ToString("D6")) throw new InvalidDataException("Control ledger segment sequence is invalid.");
        return [full, .. segments];
    }

    internal static IEnumerable<PracticeControlReceipt> ReadLedger(string mainPath, bool allowActiveTail)
    {
        var paths = LedgerPaths(mainPath);
        for (var file = 0; file < paths.Length; file++)
        {
            using var input = new FileStream(paths[file], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var line = new MemoryStream();
            var buffer = new byte[16384];
            int count;
            while ((count = input.Read(buffer)) > 0)
                for (var i = 0; i < count; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        if (line.Length > 0)
                            yield return JsonSerializer.Deserialize<PracticeControlReceipt>(line.GetBuffer().AsSpan(0, (int)line.Length), Json)
                                ?? throw new InvalidDataException("Null control ledger record.");
                        line.SetLength(0);
                    }
                    else
                    {
                        if (line.Length >= MaxLedgerBytes) throw new InvalidDataException("Control ledger record exceeds bound.");
                        line.WriteByte(buffer[i]);
                    }
                }
            if (line.Length != 0 && (!allowActiveTail || file < paths.Length - 1))
                throw new InvalidDataException("Control ledger has an incomplete durable record.");
        }
    }

    internal static void AtomicWrite(string path, byte[] bytes, bool overwrite)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(bytes); output.Flush(true); }
            File.Move(temporary, path, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

