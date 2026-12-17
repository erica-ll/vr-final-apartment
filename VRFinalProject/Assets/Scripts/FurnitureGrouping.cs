using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// Runtime groups use canonical furniture references, leaving the miniature hierarchy intact.
[DefaultExecutionOrder(10000)]
public class FurnitureGrouping : MonoBehaviour
{
    public FurnitureEditor editor;
    readonly Dictionary<FurnitureInstance, int> membership = new();
    readonly HashSet<FurnitureInstance> pending = new();
    readonly HashSet<FurnitureInstance> highlighted = new();
    int nextId;
    FurnitureInstance driver;
    FurnitureInstance[] moving;
    Pose[] before;
    Pose anchor;
    public int PendingCount => pending.Count(f => f && f.gameObject.activeInHierarchy);
    public bool IsPending(FurnitureInstance f) => f && pending.Contains(f.Canonical);
    public int GroupSize(FurnitureInstance f) => Members(f).Length;
    public FurnitureInstance[] Members(FurnitureInstance f)
    {
        if (!f) return Array.Empty<FurnitureInstance>();
        f = f.Canonical;
        if (!membership.TryGetValue(f, out int id)) return new[] { f };
        return membership.Where(p => p.Value == id && p.Key && p.Key.gameObject.activeInHierarchy).Select(p => p.Key).ToArray();
    }
    public void ToggleSelected()
    {
        if (editor.IsGrabbing || !editor.Selected) return;
        foreach (var f in Members(editor.Selected))
            if (!pending.Add(f)) pending.Remove(f);
    }
    public void ClearPending() { if (!editor.IsGrabbing) pending.Clear(); }
    public void CreateGroup()
    {
        if (editor.IsGrabbing || PendingCount < 2) return;
        var old = new Dictionary<FurnitureInstance, int>(membership);
        int id = ++nextId;
        foreach (var f in pending.Where(f => f && f.gameObject.activeInHierarchy)) membership[f] = id;
        pending.Clear();
        RecordMembership(old);
    }
    public void UngroupSelected()
    {
        if (editor.IsGrabbing || !editor.Selected) return;
        var old = new Dictionary<FurnitureInstance, int>(membership);
        foreach (var f in Members(editor.Selected)) membership.Remove(f);
        RecordMembership(old);
    }
    void RecordMembership(Dictionary<FurnitureInstance, int> old)
    {
        var current = new Dictionary<FurnitureInstance, int>(membership);
        editor.History.Record(new ActionCommand(() => Restore(old), () => Restore(current)));
    }
    void Restore(Dictionary<FurnitureInstance, int> state)
    {
        membership.Clear(); pending.Clear();
        foreach (var pair in state) if (pair.Key) membership[pair.Key] = pair.Value;
    }
    public void BeginMove(FurnitureInstance view)
    {
        // The group, plus whatever stands on top of its pieces (a TV on a TV stand) so it moves along
        var members = Members(view);
        moving = members.Concat(Riders(members)).Distinct().ToArray();
        if (moving.Length < 2) { moving = null; return; }
        driver = view;
        before = moving.Select(f => f.ApartmentPose).ToArray();
        anchor = view.ApartmentPose;
    }
    public bool EndMove()
    {
        if (moving == null) return false;
        UpdateMove();
        var targets = moving;
        var from = before;
        var to = moving.Select(f => f.ApartmentPose).ToArray();
        if (Enumerable.Range(0, targets.Length).Any(i => Vector3.Distance(from[i].position,to[i].position) > .001f || Quaternion.Angle(from[i].rotation,to[i].rotation) > .1f))
            editor.History.Record(new ActionCommand(() => Apply(targets,from), () => Apply(targets,to)));
        moving = null; driver = null;
        return true;
    }
    static void Apply(FurnitureInstance[] targets, Pose[] poses)
    {
        for (int i=0; i<targets.Length; i++) if (targets[i])
        {
            targets[i].ApartmentPose = poses[i];
            if (targets[i].Twin) targets[i].Twin.ApartmentPose = poses[i];
        }
    }
    public void UpdateMove()
    {
        if (!driver || moving == null) return;
        Pose now = driver.ApartmentPose;
        Quaternion delta = now.rotation * Quaternion.Inverse(anchor.rotation);
        var poses = new Pose[moving.Length];
        for (int i=0; i<poses.Length; i++)
        {
            var position = now.position + delta * (before[i].position - anchor.position);
            position.y = before[i].position.y; // each piece retains its own floor offset
            poses[i] = new Pose(position, delta * before[i].rotation);
        }
        Apply(moving,poses);
        // Clamp the whole footprint together, never squeeze the space between members.
        if (FloorPlacementTransformer.FloorArea is Rect area)
        {
            Bounds bounds = BoundsInRoom(moving[0]);
            foreach (var f in moving.Skip(1)) if (f) bounds.Encapsulate(BoundsInRoom(f));
            if (bounds.size.x > area.width || bounds.size.z > area.height) { Apply(moving,before); return; }
            Vector3 offset = new Vector3(Mathf.Clamp(0,area.xMin-bounds.min.x,area.xMax-bounds.max.x),0,
                Mathf.Clamp(0,area.yMin-bounds.min.z,area.yMax-bounds.max.z));
            for (int i=0; i<poses.Length; i++) poses[i].position += offset;
            Apply(moving,poses);
        }
    }
    /// Full-scale pieces standing on one of the given pieces' surface (bottom within 3 cm of the top).
    static IEnumerable<FurnitureInstance> Riders(FurnitureInstance[] bases)
    {
        foreach (var s in bases)
        {
            if (!s || !s.item || !s.item.hasSurface) continue;
            foreach (var r in FurnitureInstance.Active)
            {
                if (r == s || r.IsMini || !r.item || !r.item.placeOnSurfaces || r.HomeSpace != s.HomeSpace) continue;
                if (s.TryGetSurfaceAt(r.ApartmentPose.position, out float top) && Mathf.Abs(BoundsInRoom(r).min.y - top) < 0.03f)
                    yield return r;
            }
        }
    }
    static Bounds BoundsInRoom(FurnitureInstance f)
    {
        Bounds world = f.GetBounds(); var home = f.HomeSpace;
        var b = new Bounds(home ? home.InverseTransformPoint(world.center) : world.center, Vector3.zero);
        for (int i=0;i<8;i++)
        {
            var p = world.center + Vector3.Scale(world.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
            b.Encapsulate(home ? home.InverseTransformPoint(p) : p);
        }
        return b;
    }
    void LateUpdate()
    {
        UpdateMove();
        var wanted = new HashSet<FurnitureInstance>(pending.Where(f => f && f.gameObject.activeInHierarchy));
        if (editor.Selected) foreach (var f in Members(editor.Selected)) wanted.Add(f);
        foreach (var f in highlighted) if (f && !wanted.Contains(f)) Highlight(f,false);
        foreach (var f in wanted) Highlight(f,true);
        highlighted.Clear(); highlighted.UnionWith(wanted);
    }
    void Highlight(FurnitureInstance f, bool on)
    {
        f.SetHighlighted(on,editor.outlineMaterial,editor.fillMaterial,editor.outlineColor,editor.outlineWidth);
        if (f.Twin) f.Twin.SetHighlighted(on,editor.outlineMaterial,editor.fillMaterial,editor.outlineColor,editor.outlineWidth);
    }
    sealed class ActionCommand : IEditCommand
    {
        readonly Action undo, redo;
        public ActionCommand(Action undo, Action redo) { this.undo=undo; this.redo=redo; }
        public void Undo() => undo();
        public void Redo() => redo();
        public void Discard(bool wasUndone) { }
    }
}
