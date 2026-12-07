using System;
using System.Collections.Generic;
using UnityEngine;

/// One undoable edit. Commands are recorded AFTER the edit has already happened.
public interface IEditCommand
{
    void Undo();
    void Redo();
    /// Called when the command leaves the history for good.
    /// wasUndone = true if it was sitting in the redo list (its effect is currently undone).
    void Discard(bool wasUndone);
}

/// Undo / redo stacks shared by all editing tools.
public class EditHistory
{
    public int maxSteps = 50;
    public event Action Changed;

    readonly List<IEditCommand> m_Undo = new List<IEditCommand>();
    readonly List<IEditCommand> m_Redo = new List<IEditCommand>();

    public bool CanUndo => m_Undo.Count > 0;
    public bool CanRedo => m_Redo.Count > 0;

    public void Record(IEditCommand command)
    {
        foreach (var c in m_Redo) c.Discard(true);
        m_Redo.Clear();

        m_Undo.Add(command);
        if (m_Undo.Count > maxSteps)
        {
            m_Undo[0].Discard(false);
            m_Undo.RemoveAt(0);
        }
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var c = m_Undo[m_Undo.Count - 1];
        m_Undo.RemoveAt(m_Undo.Count - 1);
        c.Undo();
        m_Redo.Add(c);
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (!CanRedo) return;
        var c = m_Redo[m_Redo.Count - 1];
        m_Redo.RemoveAt(m_Redo.Count - 1);
        c.Redo();
        m_Undo.Add(c);
        Changed?.Invoke();
    }
}

// ---------- Commands ----------

/// Furniture was created (spawned from the menu or duplicated). Undo hides it, redo shows it again.
public class CreateCommand : IEditCommand
{
    readonly GameObject m_Target;
    public CreateCommand(GameObject target) { m_Target = target; }
    public void Undo() { if (m_Target) m_Target.SetActive(false); }
    public void Redo() { if (m_Target) m_Target.SetActive(true); }
    public void Discard(bool wasUndone) { if (wasUndone && m_Target) UnityEngine.Object.Destroy(m_Target); }
}

/// Furniture was deleted (hidden). Undo shows it again.
public class DeleteCommand : IEditCommand
{
    readonly GameObject m_Target;
    public DeleteCommand(GameObject target) { m_Target = target; }
    public void Undo() { if (m_Target) m_Target.SetActive(true); }
    public void Redo() { if (m_Target) m_Target.SetActive(false); }
    public void Discard(bool wasUndone) { if (!wasUndone && m_Target) UnityEngine.Object.Destroy(m_Target); }
}

/// Furniture was moved or rotated by grabbing it.
public class MoveCommand : IEditCommand
{
    readonly Transform m_Target;
    readonly Pose m_From, m_To;
    public MoveCommand(Transform target, Pose from, Pose to) { m_Target = target; m_From = from; m_To = to; }
    public void Undo() { if (m_Target) m_Target.SetPositionAndRotation(m_From.position, m_From.rotation); }
    public void Redo() { if (m_Target) m_Target.SetPositionAndRotation(m_To.position, m_To.rotation); }
    public void Discard(bool wasUndone) { }
}
