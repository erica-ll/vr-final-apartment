using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// Which hand is dominant. The dominant hand edits furniture; the non-dominant hand holds the miniature
/// (see MiniHandDock). Saved between sessions. Changed from the menu (CatalogMenu quick bar).
public static class Handedness
{
    const string PrefKey = "DominantHandRight";
    static bool? s_RightHanded;

    /// Fired after the dominant hand changes.
    public static event Action Changed;

    public static bool RightHanded
    {
        get
        {
            s_RightHanded ??= PlayerPrefs.GetInt(PrefKey, 1) == 1;
            return s_RightHanded.Value;
        }
        set
        {
            if (RightHanded == value) return;
            s_RightHanded = value;
            PlayerPrefs.SetInt(PrefKey, value ? 1 : 0);
            Changed?.Invoke();
        }
    }

    public static InteractorHandedness Dominant => RightHanded ? InteractorHandedness.Right : InteractorHandedness.Left;
    public static InteractorHandedness NonDominant => RightHanded ? InteractorHandedness.Left : InteractorHandedness.Right;

    /// Input System usage of the non-dominant controller, for bindings like "<XRController>{LeftHand}/gripPressed".
    public static string NonDominantUsage => RightHanded ? "{LeftHand}" : "{RightHand}";

    /// Furniture (full-scale and miniature twins) can be hovered / grabbed by every interactor except the
    /// non-dominant hand's. Interactors with no hand (e.g. the device simulator's) are allowed.
    public static bool MayEditFurniture(IXRInteractor interactor) =>
        interactor == null || interactor.handedness != NonDominant;
}
