using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Logs size and structure of every imported third-party model: Tools > Shooter > Report Models.</summary>
public static class ShooterModelReport
{
    [MenuItem("Tools/Shooter/Report Models")]
    public static void Report()
    {
        StringBuilder report = new StringBuilder("[ShooterModels]\n");
        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { "Assets/ThirdParty" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null) continue;

            GameObject instance = Object.Instantiate(model);
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds();
            foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);

            report.Append(path).Append("\n  size=").Append(bounds.size.ToString("F3"))
                .Append(" center=").Append(bounds.center.ToString("F3"))
                .Append(" renderers=").Append(renderers.Length).Append('\n');
            foreach (Renderer renderer in renderers)
            {
                report.Append("    ").Append(renderer.name).Append(" [").Append(renderer.GetType().Name).Append("] size=")
                    .Append(renderer.bounds.size.ToString("F3")).Append(" center=").Append(renderer.bounds.center.ToString("F3")).Append(" mats=");
                foreach (Material material in renderer.sharedMaterials)
                    report.Append(material != null ? material.name : "null").Append(',');
                report.Append('\n');
            }
            AnimationClip[] clips = System.Array.ConvertAll(
                System.Array.FindAll(AssetDatabase.LoadAllAssetsAtPath(path), a => a is AnimationClip && !a.name.StartsWith("__preview")),
                a => (AnimationClip)a);
            if (clips.Length > 0)
            {
                report.Append("    clips=");
                foreach (AnimationClip clip in clips) report.Append(clip.name).Append('(').Append(clip.length.ToString("F2")).Append("s),");
                report.Append('\n');
            }
            Object.DestroyImmediate(instance);
        }
        Debug.Log(report.ToString());
    }
}
