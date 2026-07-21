#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class CompanionAnimationCatalogMenu
{
    [MenuItem("Tools/Dogbeat/Rebuild Companion Animation Catalog")]
    public static void RebuildCompanionAnimationCatalog()
    {
        int count = 0;
        foreach (CompanionServerManager manager in Object.FindObjectsByType<CompanionServerManager>(FindObjectsSortMode.None))
        {
            manager.RefreshAnimationCatalog();
            EditorUtility.SetDirty(manager);
            count++;
        }
        Debug.Log(count > 0
            ? "Rebuilt Companion Animation Catalog on " + count + " CompanionServerManager instance(s)."
            : "No CompanionServerManager found in the open scene. Select the GameObject with CompanionServerManager and enter Play Mode, or add one to the scene.");
    }
}
#endif
