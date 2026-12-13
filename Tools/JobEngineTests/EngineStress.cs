using System.Diagnostics;
using System.Text.Json;
using Moniqi.JobEngine;

internal static class EngineStress
{
    public static void Run()
    {
        using var engine=new EngineSession();var clock=new Stopwatch();long bytes=0;var maximum=0;var calls=0;
        JsonElement Call(object request)
        {
            clock.Start();var json=engine.Dispatch(JsonSerializer.Serialize(request));clock.Stop();bytes+=json.Length;maximum=Math.Max(maximum,json.Length);calls++;
            using var parsed=JsonDocument.Parse(json);return parsed.RootElement.Clone();
        }
        var jobs=new[]{"PLD","WHM","SCH","DRG","NIN","BRD","BLM"};
        foreach(var job in jobs)Call(new{op="create",id=job,job});
        var start=clock.Elapsed.TotalMilliseconds;var startBytes=bytes;
        for(var frame=0;frame<600;frame++)foreach(var job in jobs)Call(new{op="advance",id=job,seconds=1d/60});
        var sixtyHz=new{Seconds=10,Actors=7,Frames=600,CpuMilliseconds=clock.Elapsed.TotalMilliseconds-start,Characters=bytes-startBytes};
        start=clock.Elapsed.TotalMilliseconds;startBytes=bytes;
        for(var frame=0;frame<100;frame++)foreach(var job in jobs)Call(new{op="advance",id=job,seconds=.1});
        var tenHz=new{Seconds=10,Actors=7,Frames=100,CpuMilliseconds=clock.Elapsed.TotalMilliseconds-start,Characters=bytes-startBytes};
        foreach(var job in jobs)Call(new{op="dispose",id=job});
        Call(new{op="create",id="long",job="BRD"});var accepted=0;var damage=0;var previous=0L;var longestAdvance=0;
        for(var frame=0;frame<7200;frame++)
        {
            if(frame%10==0)
            {
                var press=Call(new{op="press",id="long",action="BURST_SHOT",sequence="input-"+frame,targets=new[]{1}});
                if(press.GetProperty("accepted").GetBoolean())accepted++;
            }
            var step=Call(new{op="advance",id="long",seconds=.25});longestAdvance=Math.Max(longestAdvance,step.GetRawText().Length);
            foreach(var ev in step.GetProperty("events").EnumerateArray())
            {
                var sequence=ev.GetProperty("eventId").GetInt64();
                if(sequence<=previous)throw new Exception("An incremental source report replayed its event history.");previous=sequence;
                if(ev.GetProperty("kind").GetString() is "damage" or "dot")damage++;
            }
        }
        var final=Call(new{op="snapshot",id="long"});
        if(Math.Abs(final.GetProperty("time").GetDouble()-1800)>.000001||accepted<600||damage<600)throw new Exception("Thirty-minute source session did not progress: "+accepted+" inputs, "+damage+" damage, "+final.GetProperty("time").GetRawText()+" seconds.");
        var report=new{SixtyHz=sixtyHz,TenHz=tenHz,LongSession=new{Seconds=1800,AcceptedInputs=accepted,DamageEvents=damage,MaxAdvanceCharacters=longestAdvance},Calls=calls,CpuMilliseconds=clock.Elapsed.TotalMilliseconds,TotalCharacters=bytes,MaximumResponseCharacters=maximum};
        var output=Path.GetFullPath("Builds/AllJobsBridge2/engine-stress.json");Directory.CreateDirectory(Path.GetDirectoryName(output)!);File.WriteAllText(output,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
