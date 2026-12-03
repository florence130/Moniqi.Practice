using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Iced.Intel;

var image = File.ReadAllBytes(args[0]);
var hash = Convert.ToHexString(SHA256.HashData(image));
if (hash != "15A24E8E26491B0CD0CB210897B8CC3540B786CF9D982E4102F6681FEFDB3FB4")
    throw new InvalidDataException("This audit requires the November 25 CN executable.");
using var pe = new PEReader(new MemoryStream(image, false));
var sections = pe.PEHeaders.SectionHeaders;
int Offset(int rva) {
    foreach (var s in sections)
        if (rva >= s.VirtualAddress && rva - s.VirtualAddress < s.SizeOfRawData)
            return s.PointerToRawData + rva - s.VirtualAddress;
    throw new InvalidDataException($"Unmapped RVA {rva:X}");
}
int Find(string signature) {
    var pattern = signature.Split(' ');
    var hits = new List<int>();
    foreach (var s in sections.Where(s => s.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute)))
        for (var p = s.PointerToRawData; p + pattern.Length <= s.PointerToRawData + s.SizeOfRawData; p++) {
            bool match = true;
            for (var j = 0; j < pattern.Length; j++)
                if (pattern[j] != "??" && image[p + j] != Convert.ToByte(pattern[j], 16)) { match = false; break; }
            if (match) hits.Add(s.VirtualAddress + p - s.PointerToRawData);
        }
    if (hits.Count != 1) throw new InvalidDataException($"Expected one match, found {hits.Count}: {signature}");
    return hits[0];
}
var directory = pe.PEHeaders.PEHeader!.ExceptionTableDirectory;
var table = Offset(directory.RelativeVirtualAddress);
var ranges = new List<(int Start, int End)>();
for (var i = 0; i < directory.Size; i += 12)
    ranges.Add((BitConverter.ToInt32(image, table + i), BitConverter.ToInt32(image, table + i + 4)));
var sender = Find("48 89 5C 24 ?? 48 89 74 24 ?? 4C 89 64 24 ?? 55 41 56 41 57 48 8B EC 48 83 EC 70");
var heartbeat = Find("C7 44 24 ?? ?? ?? ?? ?? 48 F7 F1");
var opcode = BitConverter.ToUInt32(image, Offset(heartbeat) + 4);
var pending = new Queue<(int Probe, int Depth)>();
pending.Enqueue((sender, 0)); pending.Enqueue((heartbeat, 0)); pending.Enqueue((0x1CFEFC0, 2)); pending.Enqueue((0x1D7007E, 2));
foreach (var extra in args.Skip(2)) pending.Enqueue((Convert.ToInt32(extra, 16), 2));
var visited = new HashSet<int>();
var functions = new List<object>();
while (pending.Count > 0 && visited.Count < 48) {
    var (probe, depth) = pending.Dequeue();
    var range = ranges.FirstOrDefault(r => probe >= r.Start && probe < r.End);
    if (range.End == 0 || !visited.Add(range.Start)) continue;
    var end = Math.Min(range.End, range.Start + 0x1800);
    var decoder = Decoder.Create(64, new ByteArrayCodeReader(image[Offset(range.Start)..(Offset(range.Start) + end - range.Start)]));
    decoder.IP = (ulong)range.Start;
    var instructions = new List<string>();
    while (decoder.IP < (ulong)end) {
        decoder.Decode(out var ins);
        instructions.Add($"0x{ins.IP:X8}: {ins}");
        if (depth == 0 && ins.FlowControl == FlowControl.Call && ins.Op0Kind == OpKind.NearBranch64)
            pending.Enqueue(((int)ins.NearBranchTarget, depth + 1));
    }
    functions.Add(new { Probe = $"0x{probe:X8}", Start = $"0x{range.Start:X8}", End = $"0x{end:X8}", ExceptionEnd = $"0x{range.End:X8}", Depth = depth, Instructions = instructions });
}
string[] Instructions(int start) {
    var range = ranges.First(r => r.Start == start);
    var decoder = Decoder.Create(64, new ByteArrayCodeReader(image[Offset(range.Start)..(Offset(range.Start) + range.End - range.Start)]));
    decoder.IP = (ulong)range.Start;
    var lines = new List<string>();
    while (decoder.IP < (ulong)range.End) { decoder.Decode(out var ins); lines.Add(ins.ToString()); }
    return lines.ToArray();
}
bool Has(int start, params string[] expected) {
    var lines = Instructions(start);
    return expected.All(lines.Contains);
}
var checks = new Dictionary<string, bool> {
    ["heartbeatOpcode134"] = opcode == 134,
    ["producerFrameRbpEqualsRspPlus256"] = Has(0x1CFEFB0, "mov r11,rsp", "push rbp", "push r12", "push r14", "lea rbp,[r11-0EF8h]", "sub rsp,0FE0h"),
    ["descriptorAtRspPlus120AndSerialized48"] = Has(0x1CFEFF2, "mov dword ptr [rsp+78h],86h", "mov qword ptr [rbp-80h],30h", "lea rdx,[rsp+78h]"),
    ["clockIsFirstBodyWordAtDescriptorPlus32"] = Has(0x1CFEFF2, "mov [rbp-68h],eax"),
    ["bodyControlWordAtDescriptorPlus40IsZero"] = Has(0x1CFEFF2, "xor r13d,r13d", "mov [rsp+60h],r13d", "movups xmm0,[rsp+60h]", "movups [rbp-60h],xmm0"),
    ["senderPreservesContextDescriptorMetadataFlag"] = Has(sender, "mov rbx,rcx", "mov rsi,rdx", "mov r15,r8", "movzx r12d,r9b"),
    ["bodyCopiedFromDescriptorPlus32WithLengthMinus16"] = Has(sender, "mov r8,[rsi+8]", "lea rdx,[rsi+20h]", "sub r8,10h", "add rcx,10h", "call 0000000001DA4FF0h"),
    ["copy32UsesTwoSynchronousVectorLoadsAndStores"] = Has(0x1DA4FF0, "cmp r8,20h", "movdqu xmm1,[rdx]", "movdqu xmm2,[rdx+r8-10h]", "movdqu [rcx],xmm1", "movdqu [rcx+r8-10h],xmm2", "ret"),
    ["metadataValueCopiedByBuilder"] = Has(0x20F41E0, "mov rax,[r15]", "mov [r14+30h],rax"),
    ["queueReceivesAllocatedPacketAndOriginalFlag"] = Has(sender, "mov rbx,[rbp-28h]", "movzx r8d,r12b", "mov rdx,rbx", "call 0000000001D70040h", "mov al,1"),
};
if (checks.Any(c => !c.Value)) throw new InvalidDataException("Packet contract audit failed: " + string.Join(", ", checks.Where(c => !c.Value).Select(c => c.Key)));
var output = new { PacketContract = "cn-zoneup-48-v1", ContractChecks = checks, DiskOnly = true, NativeCallsPerformed = false, ExecutableSha256 = hash, SenderRva = $"0x{sender:X8}", HeartbeatRva = $"0x{heartbeat:X8}", HeartbeatOpcode = opcode, Functions = functions };
File.WriteAllText(args[1], JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Sender {sender:X}; heartbeat {heartbeat:X}; opcode {opcode}; {functions.Count} function ranges saved.");
