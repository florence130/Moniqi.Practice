using System.Text.Json;
using System.Text.Json.Nodes;
using Moniqi.Combat.FFLogs;

internal static class FFLogsImportTests
{
    public static void Run(Action<bool,string> check)
    {
        var root=Path.Combine(Path.GetTempPath(),"moniqi-fflogs-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var page=JsonNode.Parse("""
        {"data":{"reportData":{"report":{"code":"fixtureOnly","fights":[{"id":1,"name":"Dragonsong's Reprise","encounterID":999,"startTime":100,"endTime":200,"kill":true}],"masterData":{"actors":[{"id":1,"name":"Fixture player","type":"Player"},{"id":2,"name":"Fixture eye","type":"NPC"}]},"events":{"data":[{"timestamp":110,"type":"damage","sourceID":2,"sourceInstance":1,"targetID":1,"targetInstance":1,"amount":50,"absorbed":20,"targetResources":{"hitPoints":950,"maxHitPoints":1000}},{"timestamp":110,"type":"damage","sourceID":1,"sourceInstance":1,"targetID":2,"targetInstance":2,"amount":50},{"timestamp":120,"type":"applydebuff","targetID":1,"abilityGameID":2775},{"timestamp":130,"type":"limitbreakupdate","value":100}],"nextPageTimestamp":null}}}}}
        """)!;
        var file=Path.Combine(root,"page.json");var manifestPath=Path.Combine(root,"manifest.json");
        var manifest=new FFLogsImport.Manifest("fixtureOnly",1,"Dragonsong's Reprise","fixture-not-real","fixture-not-real","https://www.fflogs.com/reports/fixtureOnly","2026-10-25T00:00:00Z",[new("page.json",100,200)],"SYNTHETIC TEST ONLY",[2],"SYNTHETIC actor mapping");
        void Save(){File.WriteAllText(file,page.ToJsonString());File.WriteAllText(manifestPath,JsonSerializer.Serialize(manifest));}
        JsonObject Read(){Save();return FFLogsImport.Read(manifestPath);}
        void Reject(string name){try{Read();check(false,name);}catch(InvalidDataException){check(true,name);}}
        var output=Read();
        check(output["pagination"]!.GetValue<string>()=="complete"&&!output["calibrated"]!.GetValue<bool>(),"FFLogs terminal export is observations, never calibration");
        check(output["fullDutyEvidence"]!.GetValue<string>()=="unverified","FFLogs kill flag does not prove complete nine-phase duty");
        var events=output["observations"]!.AsArray();
        check(events.Count==4&&events[0]!["targetHpObservation"]!["usable"]!.GetValue<bool>(),"FFLogs resource HP sample retained");
        check(events[0]!["target"]!["instance"]!.GetValue<int>()==1&&events[1]!["target"]!["instance"]!.GetValue<int>()==2,"FFLogs actor instance identity retained");
        check(events[0]!["damageOrHealObservation"]!["rawDamage"]==null&&events[0]!["damageOrHealObservation"]!["absorbed"]!.GetValue<double>()==20,"FFLogs missing raw damage is null, absorbed preserved without base-damage inference");
        check(events[2]!["auraObservation"]!=null&&events[3]!["limitBreakObservation"]!=null,"FFLogs aura and explicit LB events retained");
        check(output["eyeCorrelationCandidates"]!.AsArray().Count==1&&output["eyeCorrelationCandidates"]![0]!["coefficient"]==null,"FFLogs timestamp association never invents eye transfer coefficient");
        check(output["sourceFiles"]![0]!["sha256"]!.GetValue<string>().Length==64&&events[0]!["reference"]!.GetValue<string>().EndsWith("/0"),"FFLogs page hash and JSON pointer retained");
        var report=page["data"]!["reportData"]!["report"]!;var paginator=report["events"]!;
        paginator["nextPageTimestamp"]=150;var incomplete=Read();check(incomplete["pagination"]!.GetValue<string>()=="incomplete","FFLogs missing next page explicitly incomplete");
        paginator.AsObject().Remove("nextPageTimestamp");Reject("FFLogs missing terminal field rejected");paginator["nextPageTimestamp"]=100;Reject("FFLogs nonadvancing cursor rejected");paginator["nextPageTimestamp"]=null;
        report["code"]="different";Reject("FFLogs report mismatch rejected");report["code"]="fixtureOnly";
        report["fights"]![0]!["name"]="Other raid";Reject("FFLogs non-DSR fight rejected");report["fights"]![0]!["name"]="Dragonsong's Reprise";
        page["errors"]=new JsonArray(new JsonObject{["message"]="partial query failure"});Reject("FFLogs GraphQL partial errors rejected");page.AsObject().Remove("errors");
        paginator["data"]![0]!["timestamp"]=99;Reject("FFLogs out-of-window event rejected");paginator["data"]![0]!["timestamp"]=110;
        paginator["data"]![0]!["targetResources"]!.AsObject().Remove("maxHitPoints");check(!Read()["observations"]![0]!["targetHpObservation"]!["usable"]!.GetValue<bool>(),"FFLogs missing maxHP cannot calibrate boss HP");
        try { Save();FFLogsImport.Write(manifestPath,file);check(false,"FFLogs source pages cannot be overwritten"); } catch(InvalidDataException){check(true,"FFLogs source pages cannot be overwritten");}
        paginator["nextPageTimestamp"]=150;
        var second=page.DeepClone();second["data"]!["reportData"]!["report"]!["events"]!["data"]=new JsonArray(new JsonObject{["type"]="damage",["timestamp"]=160,["targetID"]=2,["targetInstance"]=3,["amount"]=12});
        second["data"]!["reportData"]!["report"]!["events"]!["nextPageTimestamp"]=null;
        File.WriteAllText(Path.Combine(root,"page2.json"),second.ToJsonString());
        manifest=manifest with{Pages=[new("page.json",100,200),new("page2.json",150,200)]};
        check(Read()["pagination"]!.GetValue<string>()=="complete"&&Read()["observations"]!.AsArray().Count==5,"FFLogs continuous two-page export accepted with independent references");
        manifest=manifest with{Pages=[new("page.json",100,200),new("page2.json",151,200)]};Reject("FFLogs pagination gap rejected");
        manifest=manifest with{Pages=[new("page.json",100,200)]};
        manifest=manifest with{Region=""};Reject("FFLogs missing region metadata rejected");
        var csv=Path.Combine(root,"author.csv");
        File.WriteAllText(csv,"Source,ID,Target,Target Job,Action,Action Type,Damage Taken,Damage Mitigated,Unmitigated Amount,Damage Absorbed,Damage Blocked\nBoss,171,Fixture Player,Scholar,Test action,128,100,,200,0,\n");
        var csvManifest=new JsonObject{["format"]="author-flat-csv",["file"]="author.csv",["sourceUrl"]="https://example.invalid/synthetic",["revision"]="fixture",["expectedSha256"]=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(csv))),["metadataEvidence"]="SYNTHETIC ONLY",["patch"]=(JsonNode?)null,["region"]=(JsonNode?)null};
        File.WriteAllText(manifestPath,csvManifest.ToJsonString());var csvResult=FFLogsImport.Read(manifestPath);var sample=csvResult["observations"]![0]!;
        check(csvResult["rowCount"]!.GetValue<int>()==1&&!csvResult["officialGraphQlExport"]!.GetValue<bool>(),"Author CSV classified separately from official v2");
        check(sample["sourceReportActorId"]!.GetValue<decimal>()==171&&sample["abilityGameId"]==null,"Author CSV ID remains source actor ID, never ability ID");
        check(sample["observedNumericColumns"]!["Damage Mitigated"]==null&&sample["observedNumericColumns"]!["Damage Absorbed"]!.GetValue<decimal>()==0,"Author CSV blank and explicit zero remain distinct");
        check(sample["observedNumericColumns"]!["Unmitigated Amount"]!.GetValue<decimal>()==200&&!sample["baseDamageCalibrated"]!.GetValue<bool>(),"Author unmitigated amount never becomes calibrated server base damage");
        check(sample["dataRowIndex"]!.GetValue<int>()==1&&sample["physicalStartLine"]!.GetValue<long>()==2,"Author CSV retains row and physical line reference");
        csvManifest["expectedSha256"]="wrong";File.WriteAllText(manifestPath,csvManifest.ToJsonString());
        try{FFLogsImport.Read(manifestPath);check(false,"Author CSV hash mismatch rejected");}catch(InvalidDataException){check(true,"Author CSV hash mismatch rejected");}

    }
}
