using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Apartment/Furniture Catalog")]
public class FurnitureCatalog : ScriptableObject
{
    [Serializable]
    public class Category
    {
        public string id;
        public string displayName;
        public List<FurnitureItem> items = new List<FurnitureItem>();
    }
    public List<Category> categories = new List<Category>();
}
