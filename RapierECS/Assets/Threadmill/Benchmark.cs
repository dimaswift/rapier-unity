using System.Collections;
using System.IO;
using UnityEngine;
using System.Globalization;

public partial class Threadmill
{
    // Run each load from the same seed. The interactive test and the CLI use the same path.
    const double Warmup=1.0,TimedSeconds=2.5;
    struct Result {
        public int count,hz,ticks,frames;
        public double seconds,avg,p95,dropped;
        public string Row => string.Format(CultureInfo.InvariantCulture,
            "{0},{1},{2:F4},{3},{4:F2},{5:F3},{6:F3},{7:F2},{8:F2}",
            count,hz,seconds,ticks,ticks/seconds,avg,p95,frames/seconds,dropped);
    }
    readonly Result[] results=new Result[Loads.Length*2];
    readonly double[] trialTimes=new double[1024];
    int trialCount,trialNumber;
    double trialDropped,trialTotal;
    bool sweeping,measuring,cancelSweep,scoreboard;

    void StartSweep() {
        if(!sweeping && page==Stress) StartCoroutine(Sweep(null));
    }
    void AccumulateTrial(double ms) {
        if(trialCount<trialTimes.Length) trialTimes[trialCount++]=ms;
        trialTotal+=ms;
    }
    IEnumerator Sweep(string capture) {
        sweeping=true;
        cancelSweep=false;
        int originalRate=physicsHz,originalLoad=loadIndex;
        bool originalDebug=debug,originalBlend=interpolate;
        debug=false;
        interpolate=true;
        for(int i=0;i<results.Length && !cancelSweep;i++) {
            trialNumber=i+1;
            loadIndex=i/2;
            physicsHz=i%2==0?60:120;
            LoadStage(Stress);
            yield return null;
            // Do the toss before timing so the command batch does not bias the first tick.
            Toss();
            double begin=Time.realtimeSinceStartupAsDouble;
            int frames=0;
            while(!cancelSweep) {
                yield return null;
                double now=Time.realtimeSinceStartupAsDouble;
                PresentFrame();
                if(!measuring) {
                    if(now-begin<Warmup)continue;
                    measuring=true;
                    trialCount=0; trialTotal=trialDropped=0;
                    begin=now;
                    continue;
                }
                frames++;
                if(now-begin<TimedSeconds || trialCount==0)continue;
                System.Array.Sort(trialTimes,0,trialCount);
                results[i]=new Result {
                    count=Count,hz=physicsHz,seconds=now-begin,frames=frames,ticks=trialCount,
                    avg=trialTotal/trialCount,p95=trialTimes[(int)System.Math.Ceiling(.95*trialCount)-1],dropped=trialDropped*1000
                };
                if(capture!=null) {
                    CheckStage();
                    Debug.Log($"Stress check {Count} beads {awakeBeads} awake at {physicsHz} Hz");
                    Debug.Log("Benchmark "+results[i].Row);
                }
                break;
            }
            measuring=false;
        }
        loadIndex=originalLoad;
        physicsHz=originalRate;
        debug=originalDebug;
        interpolate=originalBlend;
        LoadStage(Stress);
        sweeping=false;
        if(cancelSweep)yield break;
        scoreboard=true;
        SetPaused(true);
        if(capture!=null) {
            var csv=new System.Text.StringBuilder("beads,physics_hz,elapsed_s,ticks,ticks_per_s,mean_step_ms,p95_step_ms,render_fps,dropped_ms\n");
            foreach(var r in results) csv.AppendLine(r.Row);
            File.WriteAllText(Path.Combine(capture,"stress.csv"),csv.ToString());
            yield return null;
            yield return new WaitForEndOfFrame();
            SaveFrame(capture,"stress-results");
            scoreboard=false;
        }
    }
    void CloseReport() {
        scoreboard=false;
        SetPaused(false);
    }
    void Report(float w,float h) {
        float x=w*.5f-551, y=h*.5f-235;
        Panel(new Rect(x,y,1102,470),Cocoa);
        Text(new Rect(x+10,y+12,1082,44),"STRESS TEST    /    Physics tick times",25,Cream);
        Text(new Rect(x+130,y+65,470,40),"60 Hz     •     16.67 ms budget",20,Brass);
        Text(new Rect(x+614,y+65,470,40),"120 Hz     •     8.33 ms budget",20,Mint);
        Text(new Rect(x+16,y+104,113,45),"Beads",17,Cream);
        for(int side=0;side<2;side++) {
            float left=x+130+side*484;
            Text(new Rect(left,y+104,118,45),"Ticks/s",17,Cream);
            Text(new Rect(left+118,y+104,118,45),"Avg ms",17,Cream);
            Text(new Rect(left+236,y+104,118,45),"P95 ms",17,Cream);
            Text(new Rect(left+354,y+104,118,45),"FPS",17,Cream);
        }
        for(int i=0;i<Loads.Length;i++) {
            float top=y+149+47*i;
            Panel(new Rect(x+14,top,1074,42),i%2==0?Cream:"F4D6B0",false);
            Text(new Rect(x+16,top,113,42),LoadLabels[i],18,Cocoa);
            for(int side=0;side<2;side++) {
                var r=results[2*i+side];
                float left=x+130+side*484;
                Text(new Rect(left,top,118,42),$"{r.ticks/r.seconds:F1}",18,Cocoa);
                Text(new Rect(left+118,top,118,42),$"{r.avg:F2}",18,Cocoa);
                Text(new Rect(left+236,top,118,42),$"{r.p95:F2}",18,r.p95>1000d/r.hz?"B5252F":Cocoa);
                Text(new Rect(left+354,top,118,42),$"{r.frames/r.seconds:F0}",18,Cocoa);
            }
        }
        Text(new Rect(x+12,y+396,880,56),"2.5 s per load after warm-up   •   Red P95 exceeds the physics tick budget",17,Cream);
        if(Press(new Rect(x+909,y+398,173,50),"Done",true)) CloseReport();
    }
}
