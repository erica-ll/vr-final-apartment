// FurnitureItem.cs
using UnityEngine;

[CreateAssetMenu(menuName = "Apartment/Furniture Item")]
public class FurnitureItem : ScriptableObject
{
    public string id;          // e.g. "sofa_01"
    public string displayName;
    public string category;    // Stable ID selected through the Inspector category dropdown.
    [Tooltip("Optional group inside the category, shown as its own menu page (e.g. \"Sofas\", \"Armchairs\"). Empty = listed directly in the category.")]
    public string subcategory;
    public GameObject prefab;
    public Sprite icon;        // 2D thumbnail

    [Header("Stacking")]
    [Tooltip("Its top is a surface other pieces can stand on (e.g. a TV stand). Pieces standing on it move along when it is moved.")]
    public bool hasSurface;
    [Tooltip("When moved over a piece with 'Has Surface', it stands on that piece's top instead of the floor (e.g. a TV).")]
    public bool placeOnSurfaces;
}