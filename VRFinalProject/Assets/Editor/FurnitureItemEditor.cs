using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(FurnitureItem))]
[CanEditMultipleObjects]
public class FurnitureItemEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script", "category");
        var category = serializedObject.FindProperty("category");
        int current = System.Array.IndexOf(FurnitureCategories.Ids, category.stringValue);
        var labels = new string[FurnitureCategories.Labels.Length + 1];
        labels[0] = current < 0 && !string.IsNullOrEmpty(category.stringValue)
            ? "Unrecognized: " + category.stringValue : "Select category";
        System.Array.Copy(FurnitureCategories.Labels, 0, labels, 1, FurnitureCategories.Labels.Length);
        EditorGUI.showMixedValue = category.hasMultipleDifferentValues;
        EditorGUI.BeginChangeCheck();
        int choice = EditorGUILayout.Popup("Category", current + 1, labels);
        if (EditorGUI.EndChangeCheck() && choice > 0)
            category.stringValue = FurnitureCategories.Ids[choice - 1];
        EditorGUI.showMixedValue = false;
        serializedObject.ApplyModifiedProperties();
    }
}
