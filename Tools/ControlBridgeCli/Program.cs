using System.Buffers.Binary;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moniqi.Control.Protocol;

public static class ControlCli
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, MaxDepth = 32, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static Task<int> Main(string[] args) => Run(args);
    public static async Task<int> Run(string[] args)
    {
        var pipeName = ControlContract.PipeName;
        var operation = "status";
        string? value = null;
        string? commandId = null;
        string? expectedRuntime = null;
        string? selectedDuty = null;
        int? selectedSeed = null;
        int[]? partyJobs = null;
        int partner = -1;
        bool readParty = false;
        string supportTarget = "";
        int selectedRole = -1;
        int practiceLevel=90;
        string? presetId = null;
        NpcSettings? npcSettings = null;
        var attempted = false;
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--party": operation = "status"; readParty = true; break;
                    case "--set-party":
                        operation = "setPartySetup";
                        partyJobs = args[++i].Split(',').Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToArray();
                        partner = int.Parse(args[++i], CultureInfo.InvariantCulture);
                        break;
                    case "--pipe": pipeName = args[++i]; break;
                    case "--expect-runtime": expectedRuntime = Guid.Parse(args[++i]).ToString("D"); break;
                    case "--duty": selectedDuty = args[++i]; break;
                    case "--seed": selectedSeed = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "status": case "--status": operation = "status"; break;
                    case "--receipt": operation = "receipt"; value = Guid.Parse(args[++i]).ToString("D"); break;
                    case "--set-speed": operation = "setSpeed"; value = args[++i]; break;
                    case "--set-invincible": operation = "setInvincible"; value = args[++i]; break;
                    case "--set-player-ai": operation = "setPlayerAi"; value = args[++i]; break;
                    case "--equip-job": operation="equipPracticeGearset"; value=args[++i]; break;
                    case "--practice-job": operation="setPracticeJob"; value=args[++i]; break;
                    case "--actual-dsr-attributes": operation="setActualDsrAttributes"; break;
                    case "--actual-dsr-party-attributes": operation="setActualDsrPartyAttributes"; break;
                    case "--practice-level": practiceLevel=int.Parse(args[++i],CultureInfo.InvariantCulture);break;
                    case "--set-player-role": operation = "setPlayerRole"; selectedRole = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "--npc-preset":
                        operation = "setNpc"; selectedRole = int.Parse(args[++i], CultureInfo.InvariantCulture); presetId = args[++i]; break;
                    case "--npc-ai":
                        operation = "setNpc";
                        npcSettings = new() { operation = "ai", id = args[++i], enabled = bool.Parse(args[++i]) };
                        if (!System.Text.RegularExpressions.Regex.IsMatch(npcSettings.id, "^actor:[0-9A-Fa-f]{8}$"))
                            throw new ArgumentException("NPC AI requires an owned actor ID.");
                        break;
                    case "--npc-move":
                        operation = "setNpc";
                        npcSettings = new() { operation = "move", id = args[++i],
                            x = float.Parse(args[++i], CultureInfo.InvariantCulture),
                            y = float.Parse(args[++i], CultureInfo.InvariantCulture),
                            z = float.Parse(args[++i], CultureInfo.InvariantCulture) };
                        if (!System.Text.RegularExpressions.Regex.IsMatch(npcSettings.id, "^actor:[0-9A-Fa-f]{8}$") ||
                            new[] { npcSettings.x, npcSettings.y, npcSettings.z }.Any(v => !float.IsFinite(v) || MathF.Abs(v) > 10000))
                            throw new ArgumentException("NPC move requires an owned actor ID and finite scenario-local coordinates within 10000.");
                        break;
                    case "--enter": operation = "enter"; value = args[++i]; break;
                    case "--leave": operation = "leave"; break;
                    case "--arm-calibration": operation = "armCalibration"; break;
                    case "--stop-calibration": operation = "stopCalibration"; break;
                    case "--refresh-combat-profile": operation = "refreshCombatProfile"; break;
                    case "--validate-npc-healing": operation = "validateNpcHealing"; break;
                    case "--arm-encounter-incoming-reference": operation = "armEncounterIncomingReference"; break;
                    case "--next-run-npc-ai": operation = "configureNextRunNpcAi"; value = args[++i]; break;
                    case "--next-run-direct-hits": operation = "configureNextRunDirectHits"; value = args[++i]; break;
                    case "--validate-practice-action": operation="validatePracticeAction"; break;
                    case "--validate-practice-job-input": operation="validatePracticeJobInput"; break;
                    case "--validate-practice-barrage-buff": operation="validatePracticeBarrageBuff"; break;
                    case "--validate-practice-barrage-shot": operation="validatePracticeBarrageShot"; break;
                    case "--validate-practice-job-support": operation="validatePracticeJobSupport"; value=args[++i]; break;
                    case "--validate-practice-job-ground": operation="validatePracticeJobGround"; value=args[++i]; break;
                    case "--support-target":
                        supportTarget=args[++i];
                        if(!System.Text.RegularExpressions.Regex.IsMatch(supportTarget,"^actor:[0-9A-Fa-f]{8}$"))throw new ArgumentException("Support target requires an owned actor ID.");
                        break;
                    case "--validate-practice-adlo": operation="validatePracticeAdlo"; break;
                    case "--validate-practice-cure": operation="validatePracticeCure"; break;
                    case "--validate-all-jobs": operation="validateAllJobs"; break;
                    case "--validate-npc-defense": operation = "validateNpcDefense"; break;
                    case "--validate-healer-barrier": operation = "validateHealerBarrier"; break;
                    case "--start": case "--jump":
                        operation = args[i] == "--start" ? "start" : "jump";
                        value = args[++i]; break;
                    case "--restart": operation = "restart"; break;
                    default: throw new ArgumentException("Usage: [status | --receipt GUID | --set-speed 0.1..3 | --set-invincible true|false | --set-player-role -1..7 | --practice-job JOB_ID | --npc-preset ROLE PRESET | --enter DUTY | --start PHASE | --jump PHASE | --restart (optional --duty ID; default dsr; --seed INT; default2026) | --leave | --refresh-combat-profile | --validate-npc-healing | --validate-npc-defense | --validate-practice-action | --arm-calibration | --stop-calibration] [--pipe NAME] [--expect-runtime GUID]");
                }
            }
            ControlCommand? command = null;
            if (selectedSeed != null && operation is not ("start" or "jump" or "restart"))
                throw new ArgumentException("--seed requires start, jump or restart.");
            if(selectedDuty != null && (operation is not ("start" or "jump" or "restart" or "setPartySetup") ||
                string.IsNullOrWhiteSpace(selectedDuty) || selectedDuty.Length > 128))
                throw new ArgumentException("--duty requires start, jump, restart or set-party and a nonempty duty ID of at most 128 characters.");
            if(practiceLevel!=90&&operation!="setPracticeJob")throw new ArgumentException("A practice level requires a practice job selection.");
            if(supportTarget.Length>0&&operation!="validatePracticeJobSupport")throw new ArgumentException("A support target requires a support action.");
            if(operation=="equipPracticeGearset")
                command = new() { action = operation, playerJob = int.Parse(value!,CultureInfo.InvariantCulture), playerLevel = 100 };
            if(operation=="setPracticeJob")
            {
                var job=int.Parse(value!,CultureInfo.InvariantCulture);
                if(job != 0 && AnoMech.Core.Combat.CombatJobCatalog.Find((uint)job)==null||practiceLevel!=90&&(job==0||practiceLevel!=100))throw new ArgumentException("Select0 to restore, a standard90 profile, or an advertised equipped level 100 profile.");
                command=new(){action=operation,playerJob=job,playerLevel=practiceLevel};
            }
            if (operation == "setSpeed")
            {
                var speed = float.Parse(value!, CultureInfo.InvariantCulture);
                if (!float.IsFinite(speed) || speed < .1f || speed > 3) throw new ArgumentException("Speed must be between 0.1 and 3.");
                command = new() { action = operation, speed = speed };
            }
            if (operation == "setInvincible") command = new() { action = operation, enabled = bool.Parse(value!) };
            if (operation == "setPlayerAi") command = new() { action = operation, enabled = bool.Parse(value!) };
            if (operation is "setPlayerRole" or "setNpc" && npcSettings == null)
            {
                if (selectedRole < (operation == "setPlayerRole" ? -1 : 0) || selectedRole > 7) throw new ArgumentOutOfRangeException(nameof(selectedRole));
                command = operation == "setPlayerRole" ? new() { action = operation, role = selectedRole }
                    : new() { action = operation, npc = new() { operation = "preset", role = selectedRole, presetId = presetId! } };
            }
            if (npcSettings != null) command = new() { action = "setNpc", npc = npcSettings };
            if (operation == "enter") command = new() { action = operation, dutyId = value! };
            if (operation == "leave") command = new() { action = operation };
            if (operation is "armCalibration" or "stopCalibration") command = new() { action = operation };
            if (operation == "refreshCombatProfile") command = new() { action = operation };
            if (operation is "setActualDsrAttributes" or "setActualDsrPartyAttributes") command = new() { action = operation };
            if (operation == "armEncounterIncomingReference") command = new() { action = operation };
            if (operation == "configureNextRunNpcAi") command = new() { action = operation, enabled = bool.Parse(value!) };
            if (operation == "configureNextRunDirectHits") command = new() { action = operation, enabled = bool.Parse(value!) };
            if (operation == "validatePracticeJobSupport")
            {
                var actionId=uint.Parse(value!,CultureInfo.InvariantCulture);
                if(actionId==0)throw new ArgumentException("A positive source-owned support action ID is required.");
                command=new(){action=operation,playerActionId=actionId,playerActionTarget=supportTarget};
            }
            if (operation == "validatePracticeJobGround")
            {
                var actionId=uint.Parse(value!,CultureInfo.InvariantCulture);
                if(actionId==0)throw new ArgumentException("A positive reviewed ground-healing placement action ID is required.");
                command=new(){action=operation,playerActionId=actionId};
            }
            if (operation is "validateNpcHealing" or "validateNpcDefense" or "validatePracticeAction" or "validatePracticeJobInput" or "validatePracticeBarrageBuff" or "validatePracticeBarrageShot" or "validatePracticeCure" or "validateAllJobs" or "validateHealerBarrier" or "validatePracticeAdlo") command = new() { action = operation };
            if (operation is "start" or "jump") command = new() { action = operation, dutyId = selectedDuty ?? "dsr", phaseId = value!, seed = selectedSeed ?? 2026 };
            if (operation == "restart") command = new() { action = operation, dutyId = selectedDuty ?? "dsr", seed = selectedSeed ?? 2026 };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(operation == "leave" ? 90 : 15));
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(timeout.Token);
            var hello = await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString("D"), operation = "hello" }, null, timeout.Token);
            Print(hello);
            if (!hello.ok || !Guid.TryParse(hello.session, out _)) throw new InvalidDataException("The server did not establish a session.");
            if (expectedRuntime != null && !string.Equals(expectedRuntime, hello.snapshot.runtimeId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The runtime changed; no command was submitted.");
            var session = hello.session;
            if (operation == "setPartySetup")
            {
                var setup = await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString("D"), session = session,
                    operation = "status", queryCommandId = ControlContract.FormationFeature }, session, timeout.Token);
                if (!setup.ok || expectedRuntime == null || setup.snapshot.runtimeId != expectedRuntime ||
                    setup.snapshot.state != "ready" || selectedDuty == null || setup.snapshot.dutyId != selectedDuty ||
                    setup.snapshot.generation != hello.snapshot.generation || setup.snapshot.partySetup is not { Length: 8 } seats ||
                    partyJobs is not { Length: 8 } || partner is < -2 or > 7 || seats.Count(s => s.player) != 1 ||
                    seats.Where((seat, i) => !seat.choices.Contains(partyJobs[i])).Any())
                    throw new InvalidOperationException("The requested formation does not match this ready arena.");
                int index = Array.FindIndex(seats, s => s.player);
                command = new() { action = operation, dutyId = selectedDuty, playerJob = seats[index].job,
                    role = index, partyJobs = partyJobs, dancePartnerSeat = partner };
            }
            if (command == null)
            {
                var response = await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString("D"), session = session,
                    operation = operation, queryCommandId = operation == "receipt" ? value! : readParty ? ControlContract.FormationFeature : "" }, session, timeout.Token);
                Print(response);
                return response.ok ? 0 : 2;
            }
            command.runtimeId = hello.snapshot.runtimeId;
            if(command.action=="setPracticeJob" && (hello.snapshot.state!="ready" ||
                !(hello.snapshot.capabilities??[]).Contains("command.setPracticeJob") ||
                !(hello.snapshot.practiceJob?.supportedJobs??[]).Any(p=>p.jobId==command.playerJob&&p.available&&p.level==command.playerLevel)))
                throw new InvalidOperationException("Practice job is unavailable in the current ready snapshot.");
            command.expectedGeneration = hello.snapshot.generation;
            commandId = Guid.NewGuid().ToString("D");
            Console.Error.WriteLine("commandId=" + commandId);
            attempted = true;
            var submitted = await Exchange(pipe, new() { requestId = commandId, session = session, operation = "command", command = command }, session, timeout.Token);
            Print(submitted);
            if (!submitted.ok && submitted.receipt == null) return 2;
            var current = submitted;
            while (current.receipt?.status is "queued" or "executing")
            {
                await Task.Delay(100, timeout.Token);
                current = await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString("D"), session = session, operation = "receipt", queryCommandId = commandId }, session, timeout.Token);
                if (!current.ok) throw new InvalidDataException("Receipt lookup failed; the command outcome remains unknown.");
            }
            if (current.receipt?.commandId != commandId) throw new InvalidDataException("The terminal receipt did not match the submitted command.");
            Print(current);
            return current.receipt.status == "completed" ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            if (attempted) Console.Error.WriteLine("Outcome unknown; do not resend. Reconnect with --receipt " + commandId);
            return attempted ? 3 : 1;
        }
    }
    private static void Print(ControlResponse response) => Console.WriteLine(JsonSerializer.Serialize(response, Json));
    private static async Task<ControlResponse> Exchange(NamedPipeClientStream pipe, ControlRequest request, string? session, CancellationToken cancellation)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(request, Json);
        if (payload.Length > ControlContract.MaxFrameBytes) throw new InvalidDataException("Request frame too large.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await pipe.WriteAsync(header, cancellation); await pipe.WriteAsync(payload, cancellation); await pipe.FlushAsync(cancellation);
        await pipe.ReadExactlyAsync(header, cancellation);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > ControlContract.MaxFrameBytes) throw new InvalidDataException("Invalid response frame size.");
        var data = new byte[length]; await pipe.ReadExactlyAsync(data, cancellation);
        var response = JsonSerializer.Deserialize<ControlResponse>(data, Json) ?? throw new InvalidDataException("Empty response.");
        if (response.protocol != ControlContract.Version || response.requestId != request.requestId || (session != null && response.session != session))
            throw new InvalidDataException("Response identity does not match the connection.");
        if (response.snapshot?.limitBreak != null && !response.snapshot.limitBreak.IsValid()) throw new InvalidDataException("Invalid limit break snapshot.");
        return response;
    }
}



