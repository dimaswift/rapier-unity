using System;
using System.IO;
using System.Globalization;
using UnityEngine;
using Rapier2D;

public partial class Threadmill
{
    // Repeatable open-air trajectory on Trail scout. Avoid blending the end of one throw
    // into the beginning of the next. The throw still goes through the normal input queue.
    const uint BallId=37;
    bool restartingThrow;
    static readonly Unity.Mathematics.float2 Launch=V(-6.5f,.3f);
    void ThrowButton() {
        SetPaused(false);
        if(!bodies.ContainsKey(BallId)) {
            Wheel(BallId,Launch.x,Launch.y,.34f,Red);
            sim.SyncTopology();
        }
        Queue(PhysicsCommand.For(BallId,ActionKind.Teleport,Launch));
        Queue(PhysicsCommand.For(BallId,ActionKind.Velocity,V(8,8),-5));
        restartingThrow=true;
    }

    // Only the opt-in CLI trace allocates this array or writes files. Sampling happens
    // after the normal Update, not in a separate simulation loop or screenshot coroutine.
    struct MotionSample {
        public int frame,pass;
        public ulong tick;
        public double wall,elapsed,displayHz;
        public float dt,blend,x,y;
    }
    MotionSample[] trace;
    string tracePath;
    int samples,throwNumber;
    double nextThrow,traceHz;
    void StartFlightTrace() {
        tracePath=Environment.GetEnvironmentVariable("THREADMILL_TRACE");
        if(string.IsNullOrEmpty(tracePath))return;
        Application.runInBackground=true;
        trace=new MotionSample[48000];
        LoadStage(4);
        SetRate(Environment.GetEnvironmentVariable("THREADMILL_HZ")=="120"?120:60);
        traceHz=Screen.mainWindowDisplayInfo.refreshRate.value;
        nextThrow=Time.realtimeSinceStartupAsDouble+1.6;
    }
    void SampleFlight() {
        double now=Time.realtimeSinceStartupAsDouble;
        if(samples==trace.Length || (now>=nextThrow && throwNumber>=3)) {
            using(var output=new StreamWriter(tracePath)) {
                output.WriteLine("throw,frame,wall_s,unity_dt_s,tick,alpha,x,y,physics_hz,display_hz,vsync,elapsed_s");
                for(int i=0;i<samples;i++) {
                    var r=trace[i];
                    output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0},{1},{2:F9},{3:F9},{4},{5:F7},{6:F7},{7:F7},{8},{9:F4},{10},{11:F9}",
                        r.pass,r.frame,r.wall,r.dt,r.tick,r.blend,r.x,r.y,physicsHz,r.displayHz,QualitySettings.vSyncCount,r.elapsed));
                }
            }
            Debug.Log($"Flight trace {samples} frames, {physicsHz} Hz physics, VSync {QualitySettings.vSyncCount}, display {Screen.mainWindowDisplayInfo.refreshRate.value} Hz");
            trace=null;
            Application.Quit();
            return;
        }
        if(now>=nextThrow) {
            ThrowButton();
            nextThrow=now+1.65;
            throwNumber++;
            return;
        }
        if(throwNumber==0 || restartingThrow)return;
        var pos=Shown(BallId);
        trace[samples++]=new MotionSample {
            pass=throwNumber,frame=Time.frameCount,tick=Physics2.Tick,wall=now,
            dt=Time.unscaledDeltaTime,blend=DisplayAlpha,x=pos.x,y=pos.y,
            displayHz=traceHz,elapsed=simulatedSeconds+accumulator
        };
    }
}
