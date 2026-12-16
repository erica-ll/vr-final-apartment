using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
[InitializeOnLoad]
public static class FurnitureGroupingValidation
{
    const string Key="FurnitureGroupValidation";
    static double start; static int stage;
    static FurnitureEditor ed; static FurnitureInstance sofa,lamp; static FurnitureToolbar toolbar;
    static Pose a,b;
    static FurnitureGroupingValidation() { EditorApplication.playModeStateChanged += s => {
        if(s==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key,false)) {
            start=EditorApplication.timeSinceStartup; stage=0; EditorApplication.update+=Tick;
        }
    }; }
    public static void Run() { SessionState.SetBool(Key,true); EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity"); EditorApplication.EnterPlaymode(); }
    static void Check(bool ok,string message) { if(!ok) throw new Exception(message); Debug.Log("GROUP PASS: "+message); }
    static void Click(string name) { var button=toolbar.panel.transform.Find("GroupControls/"+name).GetComponent<Button>(); Check(button.interactable,"Button usable: "+name); button.onClick.Invoke(); }
    static void Grab(FurnitureInstance f,bool begin) { var grab=f.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>(); if(begin) grab.selectEntered.Invoke(new UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs()); else grab.selectExited.Invoke(new UnityEngine.XR.Interaction.Toolkit.SelectExitEventArgs()); }
    static bool Near(Vector3 x,Vector3 y) => Vector3.Distance(x,y)<.002f;
    static void Tick()
    {
        if(EditorApplication.timeSinceStartup-start<3) return;
        try {
            if(stage++==0) {
                ed=FurnitureEditor.Instance; toolbar=UnityEngine.Object.FindFirstObjectByType<FurnitureToolbar>();
                sofa=ed.Spawn(AssetDatabase.LoadAssetAtPath<FurnitureItem>("Assets/Furnitures/Items/sofa_reid.asset"));
                lamp=ed.Spawn(AssetDatabase.LoadAssetAtPath<FurnitureItem>("Assets/Furnitures/Items/floor_lamp_tagarp.asset"));
                MiniApartment.Instance.Show(); return;
            }
            if(stage==2) {
                FloorPlacementTransformer.FloorArea=null;
                sofa.ApartmentPose=new Pose(Vector3.zero,Quaternion.identity);
                lamp.ApartmentPose=new Pose(new Vector3(2,0,0),Quaternion.identity);
                ed.Select(sofa); Click("Add to group"); ed.Select(lamp); Click("Add to group"); return;
            }
            if(stage==3) { Click("Group"); Check(ed.Groups.GroupSize(sofa)==2,"Two furniture grouped"); a=sofa.ApartmentPose; b=lamp.ApartmentPose; return; }
            if(stage==4) {
                Check(!toolbar.deleteButton.interactable && !toolbar.duplicateButton.interactable,"Ungroup required before individual delete or duplicate");
                Grab(sofa,true); sofa.ApartmentPose=new Pose(new Vector3(1,0,2),Quaternion.Euler(0,90,0));
                ed.Groups.UpdateMove(); Grab(sofa,false);
                Check(Near(lamp.ApartmentPose.position,new Vector3(1,0,0)),"Whole group translates and rotates preserving spacing");
                Check(Near(lamp.Twin.ApartmentPose.position,lamp.ApartmentPose.position),"Miniature follows grouped movement");
                ed.Undo(); Check(Near(sofa.ApartmentPose.position,a.position)&&Near(lamp.ApartmentPose.position,b.position),"One undo restores whole group");
                ed.Redo(); Check(Near(lamp.ApartmentPose.position,new Vector3(1,0,0)),"Redo restores whole group");
                Grab(lamp.Twin,true); var p=lamp.Twin.ApartmentPose; p.position+=new Vector3(2,0,1); lamp.Twin.ApartmentPose=p;
                ed.Groups.UpdateMove(); Grab(lamp.Twin,false);
                Check(Near(sofa.ApartmentPose.position,new Vector3(3,0,3)),"Miniature grab moves both originals");
                Check(lamp.GetComponent<FloorLampLighting>().Source.enabled,"Grouped lamp retains lighting");
                FloorPlacementTransformer.FloorArea=new Rect(-10,-10,20,20);
                Grab(sofa,true); p=sofa.ApartmentPose; p.position+=Vector3.right*100; sofa.ApartmentPose=p;
                ed.Groups.UpdateMove(); Grab(sofa,false);
                Check(sofa.GetBounds().max.x<=10.01f&&lamp.GetBounds().max.x<=10.01f,"Entire group stays inside room boundary");
                Check(Mathf.Abs(Vector3.Distance(sofa.ApartmentPose.position,lamp.ApartmentPose.position)-2)<.002f,"Boundary clamp preserves spacing");
                ed.Select(sofa); return;
            }
            if(stage==5) {
                Click("Ungroup"); Check(ed.Groups.GroupSize(sofa)==1,"Ungroup restores individual movement");
                ed.Undo(); Check(ed.Groups.GroupSize(lamp)==2,"Undo restores group membership");
                ed.Redo(); Check(ed.Groups.GroupSize(lamp)==1,"Redo removes group membership");
                ed.Select(lamp); ed.DeleteSelected(); ed.Undo(); Check(lamp.gameObject.activeInHierarchy,"Delete undo still works after ungroup");
                ed.Select(lamp); return;
            }
            if(stage==6) { Capture(); Debug.Log("GROUP VALIDATION PASSED"); Finish(0); }
        } catch(Exception e) { Debug.LogError("GROUP VALIDATION FAILED: "+e); Finish(1); }
    }
    static void Capture()
    {
        toolbar.panel.SetActive(true);
        toolbar.transform.SetPositionAndRotation(new Vector3(2000,0,0),Quaternion.identity);
        Canvas.ForceUpdateCanvases();
        var camera=new GameObject("GroupToolbarCamera").AddComponent<Camera>();
        camera.transform.position=new Vector3(2000,0,-1); camera.orthographic=true; camera.orthographicSize=.25f;
        camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.025f,.03f,.04f); camera.cullingMask=1<<5;
        var rt=new RenderTexture(1000,1000,24); camera.targetTexture=rt; camera.Render();
        var previous=RenderTexture.active; RenderTexture.active=rt;
        var image=new Texture2D(1000,1000,TextureFormat.RGB24,false); image.ReadPixels(new Rect(0,0,1000,1000),0,0); image.Apply();
        System.IO.File.WriteAllBytes("/tmp/group-toolbar.png",image.EncodeToPNG());
        RenderTexture.active=previous; camera.targetTexture=null; rt.Release();
        UnityEngine.Object.Destroy(image); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(camera.gameObject);
    }
    static void Finish(int code) { SessionState.SetBool(Key,false); EditorApplication.update-=Tick; EditorApplication.Exit(code); }
}
