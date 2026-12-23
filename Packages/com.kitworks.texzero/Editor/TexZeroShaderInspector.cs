using KitWorks.TexZero.Core;
using lilToon;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    /// <summary>
    /// Extends lilToonInspector so TexZero custom shaders retain the full lilToon UI
    /// while displaying active TexZero shader-encoded status cleanly.
    /// </summary>
    public sealed class TexZeroShaderInspector : lilToonInspector
    {
        protected override void DrawCustomProperties(Material material)
        {
            if (material == null || !material.HasProperty("_TZ_Mode")) return;

            int modeId = Mathf.RoundToInt(material.GetFloat("_TZ_Mode"));
            string modeLabel;
            switch (modeId)
            {
                case TexZeroShaderModeId.SolidColor: modeLabel = "SolidColor (Texture-Free Constant)"; break;
                case TexZeroShaderModeId.Parametric2DGS: modeLabel = $"Parametric2DGS (No-Bake 1KB, {Mathf.RoundToInt(material.GetFloat("_TZ_ParamCount"))} Gaussians)"; break;
                case TexZeroShaderModeId.TinyNeuralMLP: modeLabel = "TinyNeuralMLP (8->12->8->4 SIREN, 62 vec4)"; break;
                case TexZeroShaderModeId.VertexColorBake: modeLabel = "VertexColorBake (Mesh Vertex Color)"; break;
                case TexZeroShaderModeId.EdgeSplitSmoothFixed: modeLabel = $"EdgeSplitSmoothFixed (No-Bake 1KB, 4x4 Base + {Mathf.RoundToInt(material.GetFloat("_TZ_ParamCount"))} Edges)"; break;
                case TexZeroShaderModeId.DiffusionCurvesFixed: modeLabel = $"DiffusionCurvesFixed (No-Bake 1KB, {Mathf.RoundToInt(material.GetFloat("_TZ_ParamCount"))} Curves)"; break;
                default: modeLabel = "KeepTexture (_MainTex)"; break;
            }

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField("TexZero NDMF Encoded Shader", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Active Mode: " + modeLabel);
            Texture mainTex = material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;
            EditorGUILayout.LabelField("_MainTex Bound: " + (mainTex != null ? mainTex.name : "None (0 B VRAM)"));
            EditorGUILayout.EndVertical();
        }
    }
}
