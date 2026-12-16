using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Collections;
using Unity.Mathematics;
using Rapier2D;

public partial class Threadmill : MonoBehaviour
{
    int physicsHz=60;
    double TickDuration => 1.0/physicsHz;
    float Dt => 1f/physicsHz;
    bool interpolate=true;
    bool paused;
    double accumulator,simulatedSeconds;
    uint drag;
    float2 pointer;
    bool testing,uncapped;

    void Start() {
        // The player uses the current display's refresh cadence. Simulation Hz is independent.
        // On macOS Metal Display Link is selected at launch, before Start runs.
        uncapped=Array.IndexOf(Environment.GetCommandLineArgs(),"-threadmill-uncapped")>=0;
        QualitySettings.vSyncCount=uncapped?0:1;
        Application.targetFrameRate=-1;
        Allocate(); Scenery(); Resize(); LoadStage(0);
        StartCapture();
        if(!testing) StartFlightTrace();
    }
    void Resize() { cam.orthographicSize=Mathf.Max(5.35f,9.25f/cam.aspect); }
    void OnDestroy() {
        if(ecs!=null && ecs.IsCreated) ecs.Dispose();
        ReleaseStress(); Free(); FreeUi();
    }
    BodyState State(uint id) => EM.GetComponentData<BodyState>(bodies[id].entity);
    void Queue(PhysicsCommand cmd) {
        cmd.Sequence=order++;
        EM.GetBuffer<PhysicsCommand>(session).Add(cmd);
    }
    void ApplyRate() {
        var settings=SimulationSettings.Default;
        settings.DeltaTime=Dt;
        Physics2.Configure(settings);
    }
    void SetRate(int hz) {
        if(physicsHz==hz)return;
        // Keep the current pose, pending input and fractional wall time. No session reset.
        physicsHz=hz;
        ApplyRate();
        SnapPresentation();
        ClearMetrics();
    }
    void SetPaused(bool value) {
        if(paused==value)return;
        paused=value;
        SnapPresentation();
    }
    void SingleStep() {
        SetPaused(true);
        StepOnce();
        SnapPresentation();
        accumulator=0;
        DrawStage();
    }
    void Action() {
        SetPaused(false);
        switch(page) {
            case 0:
                foreach(uint id in new uint[]{11,12})
                    Queue(new PhysicsCommand {Id=id,Kind=ActionKind.Motor,Index=2,Vector=V(0,-direction*6),Point=V(0,8),Value=12});
                direction=-direction;
                break;
            case 1:
                if(released){LoadStage(1);return;}
                Physics2.Cut(30,V(0,-3.3f),V(0,3.8f)); released=true;
                Note("Fabric cut along the centre");break;
            case 2:
                if(released){LoadStage(2);return;}
                Queue(new PhysicsCommand{Id=20,Kind=ActionKind.BodyType,Index=(uint)BodyType.Dynamic});
                Queue(PhysicsCommand.For(20,ActionKind.Velocity,V(0,-8)));
                released=true;break;
            case 3:
                Queue(new PhysicsCommand{Id=1,Kind=ActionKind.Motor,Index=2,Vector=V(0,direction*3.1f),Point=V(0,12),Value=70});
                Queue(new PhysicsCommand{Id=4,Kind=ActionKind.Motor,Vector=V(direction>0?.6f:3.1f,0),Point=V(50,7),Value=290});
                direction=-direction;break;
            case 4: if(jump<=.01f)jump=7.8f;break;
            case 5: DropToys();break;
            case 6: Verify();break;
            case 7: direction=-direction;break;
            case Stress: Toss();break;
        }
    }
    void Verify() {
        var history=new CheckpointRing(1);
        ulong tick=Physics2.Tick;
        history.Capture(Physics2);
        // The authoritative world receives the input immediately. The local world
        // predicts 12 neutral ticks, then restores and replays the delayed frame.
        using var remote=new RapierWorld();
        remote.Restore(Physics2.Save());
        var bytes=new NativeList<byte>(Allocator.Temp);
        var decoded=new NativeList<PhysicsCommand>(Allocator.Temp);
        using var input=new NativeArray<PhysicsCommand>(new[]{PhysicsCommand.For(10,ActionKind.Impulse,V(16,3))},Allocator.Temp);
        InputFrame.Encode(tick,input,ref bytes);
        remote.Step(input);
        for(int i=1;i<120;i++) remote.Step();
        for(int i=0;i<12;i++) Physics2.Step();
        InputFrame.Decode(tick,bytes.AsArray(),ref decoded);
        if(!history.TryRewind(Physics2,tick)) throw new InvalidOperationException("Checkpoint expired");
        Physics2.Step(decoded.AsArray());
        for(int i=1;i<120;i++) Physics2.Step();
        bytes.Dispose();decoded.Dispose();
        var first=remote.Save();
        var final=Physics2.Save();
        bool same=first.AsSpan().SequenceEqual(final);
        string digest=BitConverter.ToString(final,final.Length-32,5).Replace("-","");
        string result=same?"Replay matched   /   "+digest:"Replay mismatch";
        Note(result);if(same) Debug.Log(result);else Debug.LogError(result);sim.Publish(session);
        simulatedSeconds+=120*TickDuration;
        SamplePresentation();SnapPresentation();
    }
    void Scout() {
        var keys=Keyboard.current;
        float axis=testing?1:keys==null?0:(keys.aKey.isPressed||keys.leftArrowKey.isPressed?-1:0)+(keys.dKey.isPressed||keys.rightArrowKey.isPressed?1:0);
        var body=State(10);
        jump-=Dt*16;
        var q=SceneQuery.Create(QueryKind.Character,body.Position,V(axis*4.8f,jump)*Dt);
        q.Shape=ColliderSpec.Capsule(.44f,.56f);q.Exclude=10;q.StepHeight=.52f;q.SnapDistance=.19f;q.Flags=QueryFlags.NoSensors;
        Physics2.Query(q,ref hits);
        var move=hits[0]; if((move.Flags&1)!=0 && jump<0)jump=0;
        Queue(PhysicsCommand.For(10,ActionKind.KinematicTarget,body.Position+move.Point));
        Queue(PhysicsCommand.For(13,ActionKind.KinematicTarget,V(2.2f,-1.95f+.47f*math.sin((float)simulatedSeconds*2))));
        q=SceneQuery.Create(QueryKind.Ray,body.Position,V(axis<0?-1:1,0),4);q.Exclude=10;
        Physics2.Query(q,ref hits);
        beamOffset=hits.Length>0?hits[0].Point-body.Position:q.Direction*4;
    }
    void StepOnce() {
        if(page==4) Scout();
        if(page==7) Queue(PhysicsCommand.For(10,ActionKind.PidTarget,V(-4*direction,1.14f),direction>0?0:-.23f));
        if(drag!=0 && bodies.ContainsKey(drag)){
            var b=State(drag);
            float2 impulse=(math.clamp(pointer-b.Position,-2,2)*100-b.Velocity*12)*Dt*b.Mass;
            Queue(PhysicsCommand.For(drag,ActionKind.Impulse,impulse));
        }
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        sim.Advance(session);
        RecordStep(System.Diagnostics.Stopwatch.GetTimestamp()-started);
        simulatedSeconds+=TickDuration;
        SamplePresentation();
        order=0;
        var events=EM.GetBuffer<PhysicsEvent>(session);
        foreach(var e in events) {
            if(e.Kind==EventKind.JointBroken) {broken++;Note(broken+" joints broken");}
            if(e.Kind==EventKind.SensorEnter)Note("Checkpoint reached");
            if(e.Kind==EventKind.PieceCreated)Note("New fabric piece");
        }
    }
    void InputTick() {
        var k=Keyboard.current;
        if(k!=null) {
            if(page==Stress && k.bKey.wasPressedThisFrame) { StartSweep();return; }
            if(page==4 && k.fKey.wasPressedThisFrame) ThrowButton();
            if(k.rKey.wasPressedThisFrame) LoadStage(page);
            if(k.tabKey.wasPressedThisFrame) LoadStage((page+1)%Names.Length);
            if(k.spaceKey.wasPressedThisFrame)Action();
            if(k.pKey.wasPressedThisFrame) SetPaused(!paused);
            if(k.hKey.wasPressedThisFrame) SetRate(physicsHz==60?120:60);
            if(k.iKey.wasPressedThisFrame) interpolate=!interpolate;
            if(page==Stress) {
                if(k.leftBracketKey.wasPressedThisFrame) SelectLoad(loadIndex-1);
                if(k.rightBracketKey.wasPressedThisFrame) SelectLoad(loadIndex+1);
            }
            if(k.gKey.wasPressedThisFrame) debug=!debug;
            if(k.periodKey.wasPressedThisFrame) SingleStep();
            for(int i=0;i<Names.Length;i++) if(k[(Key)((int)Key.Digit1+i)].wasPressedThisFrame) LoadStage(i);
        }
        var mouse=Mouse.current;
        if(mouse==null)return;
        var screen=mouse.position.ReadValue();
        var ray=cam.ScreenPointToRay(screen);
        var p=ray.GetPoint(-ray.origin.z/ray.direction.z);
        pointer=V(p.x,p.y);
        if(!mouse.leftButton.isPressed)drag=0;
        if(mouse.leftButton.wasPressedThisFrame && screen.y>Screen.height*.15f && screen.y<Screen.height*.85f) {
            var q=SceneQuery.Create(QueryKind.Point,pointer); q.Flags=QueryFlags.NoFixed|QueryFlags.NoKinematic|QueryFlags.NoSensors;
            Physics2.Query(q,ref hits);
            if(hits.Length>0){
                uint id=hits[0].Id;
                if(bodies.ContainsKey(id)) drag=id;
                else if(page!=Stress && id!=0) Queue(PhysicsCommand.For(id,ActionKind.SoftImpulse,V(1,5)));
            }
        }
    }
    // During catch-up show the last complete pose. Avoid extrapolating past contacts.
    float DisplayAlpha => (float)Math.Min(1,accumulator/TickDuration);
    void AdvanceTime(double elapsed) {
        if(paused)return;
        accumulator+=elapsed;
        if(accumulator+1e-12<TickDuration)return;
        // A short hitch can be worked off over several frames. Above eight queued
        // steps discard only whole intervals of wall time, preserving the display phase.
        double excess=Math.Floor((accumulator+1e-12)/TickDuration)-8;
        if(excess>0) {
            double dropped=excess*TickDuration;
            accumulator-=dropped;
            lostSeconds+=dropped;
            if(measuring) trialDropped+=dropped;
        }
        // Yield to input and rendering at a step boundary after one frame of CPU work.
        // Leave unprocessed time on the clock. Never change the native dt or skip tick IDs.
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        do {
            StepOnce();
            accumulator=Math.Max(0,accumulator-TickDuration);
            if(accumulator+1e-12<TickDuration)return;
        } while(System.Diagnostics.Stopwatch.GetTimestamp()-start < System.Diagnostics.Stopwatch.Frequency/60);
    }
    // Unity supplies a refresh-aligned delta with CAMetalDisplayLink. Sampling a wall clock
    // mid-frame would introduce variation from CPU scheduling and the work of the last tick.
    void PresentFrame() {
        AdvanceTime(Time.unscaledDeltaTime);
        DrawStage(!paused && interpolate ? DisplayAlpha : 1f);
        RecordFrame();
    }
    void Update() {
        Resize();
        if(testing)return;
        if(sweeping || scoreboard) {
            if(Keyboard.current?.escapeKey.wasPressedThisFrame==true) {
                if(sweeping) cancelSweep=true;
                else CloseReport();
            }
            return;
        }
        if(trace==null) InputTick();
        if(sweeping)return;
        PresentFrame();
        if(trace!=null) SampleFlight();
    }
}
