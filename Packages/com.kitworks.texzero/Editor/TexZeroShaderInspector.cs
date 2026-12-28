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
                case TexZeroShaderModeId.Tex2DCrispEdge: modeLabel = "Tex2DCrispEdge (Zero-Bake Subpixel CrispEdge v1/v2)"; break;
                default: modeLabel = "KeepTexture (_MainTex)"; break;
            }

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField("TexZero NDMF Encoded Shader", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Active Mode: " + modeLabel);
            Texture mainTex = material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;
            EditorGUILayout.LabelField("_MainTex Bound: " + (mainTex != null ? $"{mainTex.name} ({mainTex.width}x{mainTex.height})" : "None (0 B VRAM)"));

            if (modeId == TexZeroShaderModeId.Tex2DCrispEdge && material.HasProperty("_TZ_CrispEdgeStrength"))
            {
                EditorGUI.BeginChangeCheck();
                var ver = (TexZeroCrispBoundaryVersion)Mathf.RoundToInt(material.GetFloat("_TZ_CrispVersion"));
                ver = (TexZeroCrispBoundaryVersion)EditorGUILayout.EnumPopup("Crisp Algorithm Version", ver);
                float str = EditorGUILayout.Slider("Crisp Strength", material.GetFloat("_TZ_CrispEdgeStrength"), 0f, 1f);
                float thr = EditorGUILayout.Slider("Color-Diff Threshold (Skin Guard)", material.GetFloat("_TZ_CrispEdgeThreshold"), 0.02f, 0.50f);
                float rcas = material.HasProperty("_TZ_RcasStrength") ? EditorGUILayout.Slider("0-Fetch RCAS Strength", material.GetFloat("_TZ_RcasStrength"), 0f, 1f) : 0f;
                float mn = material.HasProperty("_TZ_MicroNormalStrength") ? EditorGUILayout.Slider("RNM Micro-Normal Strength", material.GetFloat("_TZ_MicroNormalStrength"), 0f, 1f) : 0f;
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(material, "Edit Tex2DCrispEdge Parameters");
                    material.SetFloat("_TZ_CrispVersion", (float)ver);
                    material.SetFloat("_TZ_CrispEdgeStrength", str);
                    material.SetFloat("_TZ_CrispEdgeThreshold", thr);
                    if (material.HasProperty("_TZ_RcasStrength")) material.SetFloat("_TZ_RcasStrength", rcas);
                    if (material.HasProperty("_TZ_MicroNormalStrength")) material.SetFloat("_TZ_MicroNormalStrength", mn);
                    EditorUtility.SetDirty(material);
                }
            }
            EditorGUILayout.EndVertical();
        }
    }
}
