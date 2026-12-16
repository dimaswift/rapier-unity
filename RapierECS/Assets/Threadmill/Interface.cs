using UnityEngine;
using System.Collections;
using System.IO;

public partial class Threadmill
{
    Font font;
    ulong labelTick;
    string labelFps,counter;
    GUIStyle textStyle;
    void FreeUi() { if(font)Destroy(font); }
    void InitUi() {
        font=Font.CreateDynamicFontFromOSFont(new[]{"Avenir Next","Trebuchet MS","Arial"},32);
        textStyle=new GUIStyle(GUI.skin.label) {font=font,alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip};
    }
    void Panel(Rect r,string color,bool shadow=true) {
        if(shadow) GUI.DrawTexture(new Rect(r.x,r.y+4,r.width,r.height),Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,new Color(.13f,.06f,.1f,.32f),0,13);
        GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,Dye(color).linear,0,13);
    }
    void Text(Rect r,string value,int size,string color,bool bold=true,bool left=false) {
        textStyle.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
        textStyle.fontSize=size;
        textStyle.alignment=left?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter;
        textStyle.normal.textColor=Dye(color);
        GUI.Label(r,value,textStyle);
    }
    bool Press(Rect r,string label,bool active=false,int size=19) {
        bool over=r.Contains(Event.current.mousePosition);
        Panel(r,active?Teal:over?Brass:Cream);
        Text(r,label,size,active?Cream:Cocoa);
        return GUI.Button(r,GUIContent.none,GUIStyle.none);
    }
    void OnGUI() {
        if(ecs==null)return;
        if(textStyle==null)InitUi();
        float k=Mathf.Min(Screen.width/1440f,Screen.height/760f);
        float w=Screen.width/k,h=Screen.height/k;
        GUI.matrix=Matrix4x4.Scale(new Vector3(k,k,1));
        if(scoreboard || sweeping) {
            if(scoreboard) Report(w,h);
            else {
                Panel(new Rect(w/2-526,27,1052,56),Cocoa);
                Text(new Rect(w/2-514,27,862,56),$"Benchmark    {trialNumber} / {results.Length}     •     {Count:N0} beads     •     {physicsHz} Hz     •     {fpsLabel}     •     "+(measuring?"Sampling":"Warm-up"),20,Cream);
                if(Press(new Rect(w/2+360,30,162,50),"Cancel")) cancelSweep=true;
                Panel(new Rect(w/2-427,h-92,854,50),Cocoa);
                Text(new Rect(w/2-425,h-92,850,50),stressLabel,17,Cream);
            }
            GUI.matrix=Matrix4x4.identity;
            return;
        }
        Panel(new Rect(24,24,226,60),Cocoa);
        Text(new Rect(28,24,218,60),"THREADMILL",27,Cream);
        Panel(new Rect(260,28,272,52),Cream);
        ulong tick=Physics2.Tick;
        if(tick!=labelTick || labelFps!=fpsLabel) {
            labelTick=tick; labelFps=fpsLabel;
            counter=$"{fpsLabel}   /   Tick {tick:D5}";
        }
        Text(new Rect(264,28,264,52),counter,17,Cocoa);
        if(Press(new Rect(548,28,98,52),"60 Hz",physicsHz==60)) SetRate(60);
        if(Press(new Rect(652,28,98,52),"120 Hz",physicsHz==120)) SetRate(120);
        if(Press(new Rect(762,28,134,52),interpolate?"Smooth on":"Smooth off",interpolate,17)) interpolate=!interpolate;
        if(Press(new Rect(w-486,28,135,52),debug?"Hide lines":"Colliders",debug)) debug=!debug;
        if(Press(new Rect(w-341,28,107,52),paused?"Resume":"Pause",paused)) SetPaused(!paused);
        if(Press(new Rect(w-224,28,90,52),"Step")) SingleStep();
        if(Press(new Rect(w-124,28,97,52),"Reset")) LoadStage(page);
        if(page==Stress) {
            Panel(new Rect(w/2-427,96,854,43),Cocoa);
            Text(new Rect(w/2-425,96,850,43),stressLabel,17,Cream);
            if(Press(new Rect(w/2+442,94,164,47),"Benchmark",false,17)) {
                StartSweep(); GUIUtility.ExitGUI();
            }
            Panel(new Rect(w/2-405,h-146,810,54),Cocoa);
            Text(new Rect(w/2-400,h-146,112,54),"Beads",19,Cream);
            for(int i=0;i<Loads.Length;i++) {
                if(Press(new Rect(w/2-285+i*107,h-143,100,47),LoadLabels[i],i==loadIndex,18)) {
                    SelectLoad(i); GUIUtility.ExitGUI();
                }
            }
            if(Press(new Rect(w/2+260,h-143,142,47),"Toss",true)) Action();
        } else {
            string hint=noticeEnd>Time.unscaledTime && notice!=""?notice:Tips[page];
            Panel(new Rect(w/2-332,h-146,664,54),Cocoa);
            Text(new Rect(w/2-324,h-146,490,54),hint,19,Cream);
            if(page==4 && Press(new Rect(w/2+345,h-144,145,50),"Throw",true,19)) ThrowButton();
            if(Press(new Rect(w/2+163,h-144,167,50),released&&(page==1||page==2)?"Rebuild":Actions[page],true,20))Action();
        }
        for(int i=0;i<Names.Length;i++) {
            var r=new Rect(w/2-680+i*152,h-76,144,50);
            if(Press(r,Names[i],page==i,18)) { LoadStage(i); GUIUtility.ExitGUI(); }
        }
        GUI.matrix=Matrix4x4.identity;
    }
    void StartCapture() {
        string path=System.Environment.GetEnvironmentVariable("THREADMILL_CAPTURE");
        if(!string.IsNullOrEmpty(path)){
            testing=true;
            Application.runInBackground=true;
            StartCoroutine(Capture(path));
        }
    }
    void CheckPacing(int hz) {
        LoadStage(0);
        ulong start=Physics2.Tick;
        SetRate(hz);
        if(Physics2.Tick!=start || Application.targetFrameRate!=-1 || QualitySettings.vSyncCount!=(uncapped?0:1))
            Debug.LogError("Pacing error on rate change");
        // Use an unobstructed native body to independently check the step duration.
        Physics2.Spawn(Rapier2D.BodySpec.Create(91234,V(20,3),Rapier2D.ColliderSpec.Ball(.1f)));
        Action();
        for(int i=0;i<60;i++) AdvanceTime(1d/240);
        float speed=-Physics2.GetBody(91234).Velocity.y;
        Physics2.Remove(91234);
        if(Physics2.Tick-start!=(ulong)(hz/4) || Mathf.Abs(speed-9.81f*.25f)>.002f)
            Debug.LogError($"Pacing error at {hz} Hz, speed {speed}");
        var b=bodies[10];
        var expected=(b.previous.Position+b.current.Position)*.5f;
        var before=Physics2.Save();
        AdvanceTime(.5*TickDuration);
        DrawStage(DisplayAlpha);
        if(Unity.Mathematics.math.distance(expected,Shown(10))>.00001f ||
           Unity.Mathematics.math.distance(b.previous.Position,b.current.Position)<.00001f ||
           !System.Linq.Enumerable.SequenceEqual(before,Physics2.Save()))
            Debug.LogError($"Interpolation error at {hz} Hz");
        SetPaused(true);
        var pausedTick=Physics2.Tick;
        AdvanceTime(.1);
        SingleStep();
        if(Physics2.Tick!=pausedTick+1 || Unity.Mathematics.math.distance(Shown(10),State(10).Position)>.00001f)
            Debug.LogError("Single step error");
        Debug.Log($"Pacing {hz} Hz / native speed {speed:F4} / tick count {pausedTick-start} / interpolation checked");
    }
    IEnumerator MeasureRendering() {
        ClearMetrics();
        double begin=Time.realtimeSinceStartupAsDouble;
        while(true) {
            yield return null;
            double now=Time.realtimeSinceStartupAsDouble;
            PresentFrame();
            if(now-begin>1.45)break;
        }
        Debug.Log($"Frame sample {Names[page]} {physicsHz} Hz / {fpsLabel} / {stressLabel}");
    }
    void CheckStage() {
        if(page==7 && State(10).Position.x<3) Debug.LogError("PID did not move the basket");
        if(page==2 && broken==0) Debug.LogError("Bridge did not break");
        if(page==1 && soft.Length<5) Debug.LogError("Cut did not separate the fabric");
        if(page==0 && State(10).Position.x < -4.5f) Debug.LogError("Wagon did not move");
        if(page==Stress) {
            if(awakeBeads!=Count) Debug.LogError("Wrong number of awake beads");
            for(int i=0;i<Count;i++) {
                var p=currentBeads[i];
                if(!Unity.Mathematics.math.all(Unity.Mathematics.math.isfinite(p)) ||
                   Mathf.Abs(p.x)>8.65f || p.y< -3.4f || p.y>5.6f) {
                    Debug.LogError($"Escaped bead {i} at {p}"); break;
                }
            }
        }
    }
    IEnumerator Capture(string path) {
        Directory.CreateDirectory(path);
        yield return new WaitForSecondsRealtime(1.2f);
        yield return MeasureRendering();
        CheckPacing(120);CheckPacing(60);
        for(int run=1;run<=2;run++) {
            SetRate(60*run);
            for(int i=0;i<Names.Length;i++) {
                LoadStage(i);
                debug=i==5;
                for(int j=0;j<65*run;j++) StepOnce();
                if(i==Stress) yield return MeasureRendering();
                DrawStage();
                yield return null;
                yield return new WaitForEndOfFrame();
                if(run==1) SaveFrame(path,i+"-start");
                if(i==2 && broken!=0) Debug.LogError("Bridge broke before impact");
                Debug.Log($"Threadmill {physicsHz}Hz {i} before tick {Physics2.Tick} pieces {soft.Length} broken {broken}");
                Action();
                for(int j=0;j<55*run;j++) StepOnce();
                DrawStage();
                yield return null;
                yield return new WaitForEndOfFrame();
                if(run==1 || i==Stress) SaveFrame(path,i+(run==1?"-action":"-120hz"));
                CheckStage();
                Debug.Log($"Threadmill {physicsHz}Hz {i} action tick {Physics2.Tick} pieces {soft.Length} broken {broken}");
            }
            LoadStage(2);
            for(int i=0;i<600*run;i++) StepOnce();
            if(broken>0) Debug.LogError("Bridge broke at rest");
            Action();
            for(int i=0;i<90*run;i++) StepOnce();
            if(broken==0) Debug.LogError("Bridge stayed asleep at impact");
        }
        yield return Sweep(path);
        LoadStage(0);
        Debug.Log("Threadmill QA complete");
        Application.Quit();
    }
    void SaveFrame(string path,string name) {
        var tex=ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes(Path.Combine(path,name+".png"),tex.EncodeToPNG()); Destroy(tex);
    }
}
