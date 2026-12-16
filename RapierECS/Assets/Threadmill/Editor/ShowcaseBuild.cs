using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEditor.Build.Reporting;

public static class ShowcaseBuild
{
    const string Scene="Assets/Scenes/Threadmill.unity";
    public static void SceneSetup() {
        if(!Application.isBatchMode) throw new System.InvalidOperationException("Run the generator in batch mode.");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var root=new GameObject("Threadmill • Rapier 2D");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
        root.AddComponent<Threadmill>();
        EditorSceneManager.SaveScene(scene,Scene);
    }
    public static void Build() {
        var path=System.Environment.GetEnvironmentVariable("THREADMILL_PLAYER") ?? "Builds/Threadmill.app";
        var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes=new[]{Scene}, locationPathName=path, target=BuildTarget.StandaloneOSX, options=BuildOptions.None
        });
        if(report.summary.result!=BuildResult.Succeeded) throw new System.Exception(report.summary.result.ToString());
    }
}
