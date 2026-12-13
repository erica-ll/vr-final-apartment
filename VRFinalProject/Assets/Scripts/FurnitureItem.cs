// FurnitureItem.cs
using UnityEngine;

[CreateAssetMenu(menuName = "Apartment/Furniture Item")]
public class FurnitureItem : ScriptableObject
{
    public string id;          // e.g. "sofa_01"
    public string displayName;
    public string category;    // Stable ID selected through the Inspector category dropdown.
    public GameObject prefab;
    public Sprite icon;        // 2D thumbnail
}