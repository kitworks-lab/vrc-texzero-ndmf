using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    public sealed class TexZeroAvatarGuardScanResult
    {
        public readonly Dictionary<Material, TexZeroMaterialGuardInfo> MaterialGuards = new Dictionary<Material, TexZeroMaterialGuardInfo>();
        public int ScannedControllers;
        public int ScannedClips;

        public TexZeroMaterialGuardInfo GetGuardForMaterial(Material mat)
        {
            if (mat == null) return null;
            return MaterialGuards.TryGetValue(mat, out TexZeroMaterialGuardInfo info) ? info : null;
        }
    }

    /// <summary>
    /// Scans VRCAvatarDescriptor animation layers (FX / Gesture / Action / Additive / Base + Special),
    /// child Animators, and Modular Avatar MergeAnimator components (via safe reflection) to detect
    /// material swaps (PPtrCurve), UV animations (_MainTex_ST / _EmissionMap_ST), and animated material
    /// properties (_Color, _EmissionColor, _UseBumpMap, etc.).
    /// </summary>
    public static class TexZeroAnimationGuard
    {
        private static readonly Regex MaterialSlotRegex = new Regex(@"^m_Materials\.Array\.data\[(\d+)\]$", RegexOptions.Compiled);

        public static TexZeroAvatarGuardScanResult ScanAvatar(GameObject avatarRoot)
        {
            var result = new TexZeroAvatarGuardScanResult();
            if (avatarRoot == null) return result;

            var controllers = new HashSet<RuntimeAnimatorController>();
            var clips = new HashSet<AnimationClip>();

            CollectControllersFromAvatar(avatarRoot, controllers);
            result.ScannedControllers = controllers.Count;

            foreach (RuntimeAnimatorController rac in controllers)
            {
                CollectClipsFromController(rac, clips);
            }
            result.ScannedClips = clips.Count;

            Transform rootT = avatarRoot.transform;
            foreach (AnimationClip clip in clips)
            {
                if (clip == null) continue;
                ScanClip(clip, rootT, result);
            }

            return result;
        }

        private static void CollectControllersFromAvatar(GameObject avatarRoot, HashSet<RuntimeAnimatorController> controllers)
        {
            // 1. All Animator components under avatar
            Animator[] animators = avatarRoot.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null && animators[i].runtimeAnimatorController != null)
                    controllers.Add(animators[i].runtimeAnimatorController);
            }

            // 2. VRCAvatarDescriptor (baseAnimationLayers + specialAnimationLayers) and ModularAvatarMergeAnimator via safe reflection
            Component[] allComponents = avatarRoot.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < allComponents.Length; i++)
            {
                Component c = allComponents[i];
                if (c == null) continue;
                Type t = c.GetType();
                string fullName = t.FullName ?? string.Empty;

                if (fullName == "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor")
                {
                    ExtractVrcLayerControllers(c, t, "baseAnimationLayers", controllers);
                    ExtractVrcLayerControllers(c, t, "specialAnimationLayers", controllers);
                }
                else if (fullName == "nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator")
                {
                    ExtractMemberController(c, t, "animator", controllers);
                }
            }
        }

        private static void ExtractVrcLayerControllers(Component descriptor, Type type, string fieldName, HashSet<RuntimeAnimatorController> controllers)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            object val = null;
            FieldInfo fi = type.GetField(fieldName, flags);
            if (fi != null) val = fi.GetValue(descriptor);
            else
            {
                PropertyInfo pi = type.GetProperty(fieldName, flags);
                if (pi != null) val = pi.GetValue(descriptor);
            }

            if (!(val is IEnumerable enumerable)) return;
            foreach (object layer in enumerable)
            {
                if (layer == null) continue;
                Type lt = layer.GetType();
                FieldInfo ctrlField = lt.GetField("animatorController", flags);
                if (ctrlField != null)
                {
                    var rac = ctrlField.GetValue(layer) as RuntimeAnimatorController;
                    if (rac != null) controllers.Add(rac);
                }
            }
        }

        private static void ExtractMemberController(Component comp, Type type, string memberName, HashSet<RuntimeAnimatorController> controllers)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            FieldInfo fi = type.GetField(memberName, flags);
            if (fi != null && fi.GetValue(comp) is RuntimeAnimatorController racF)
            {
                controllers.Add(racF);
                return;
            }
            PropertyInfo pi = type.GetProperty(memberName, flags);
            if (pi != null && pi.GetValue(comp) is RuntimeAnimatorController racP)
            {
                controllers.Add(racP);
            }
        }

        private static void CollectClipsFromController(RuntimeAnimatorController rac, HashSet<AnimationClip> clips)
        {
            if (rac == null) return;

            if (rac is AnimatorOverrideController aoc)
            {
                var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(overrides);
                for (int i = 0; i < overrides.Count; i++)
                {
                    if (overrides[i].Value != null) clips.Add(overrides[i].Value);
                    else if (overrides[i].Key != null) clips.Add(overrides[i].Key);
                }
                if (aoc.runtimeAnimatorController != null && aoc.runtimeAnimatorController != rac)
                    CollectClipsFromController(aoc.runtimeAnimatorController, clips);
            }
            else if (rac is AnimatorController ac)
            {
                var visitedMachines = new HashSet<AnimatorStateMachine>();
                var visitedTrees = new HashSet<BlendTree>();
                AnimatorControllerLayer[] layers = ac.layers;
                if (layers != null)
                {
                    for (int i = 0; i < layers.Length; i++)
                    {
                        CollectClipsFromStateMachine(layers[i].stateMachine, clips, visitedMachines, visitedTrees);
                    }
                }
            }

            // Fallback: RuntimeAnimatorController.animationClips catches any remaining direct clip references
            AnimationClip[] direct = rac.animationClips;
            if (direct != null)
            {
                for (int i = 0; i < direct.Length; i++)
                    if (direct[i] != null) clips.Add(direct[i]);
            }
        }

        private static void CollectClipsFromStateMachine(
            AnimatorStateMachine sm,
            HashSet<AnimationClip> clips,
            HashSet<AnimatorStateMachine> visitedMachines,
            HashSet<BlendTree> visitedTrees)
        {
            if (sm == null || !visitedMachines.Add(sm)) return;

            ChildAnimatorState[] states = sm.states;
            if (states != null)
            {
                for (int i = 0; i < states.Length; i++)
                {
                    CollectClipsFromMotion(states[i].state != null ? states[i].state.motion : null, clips, visitedTrees);
                }
            }

            ChildAnimatorStateMachine[] subs = sm.stateMachines;
            if (subs != null)
            {
                for (int i = 0; i < subs.Length; i++)
                {
                    CollectClipsFromStateMachine(subs[i].stateMachine, clips, visitedMachines, visitedTrees);
                }
            }
        }

        private static void CollectClipsFromMotion(Motion motion, HashSet<AnimationClip> clips, HashSet<BlendTree> visitedTrees)
        {
            if (motion == null) return;
            if (motion is AnimationClip clip)
            {
                clips.Add(clip);
            }
            else if (motion is BlendTree bt && visitedTrees.Add(bt))
            {
                ChildMotion[] children = bt.children;
                if (children != null)
                {
                    for (int i = 0; i < children.Length; i++)
                        CollectClipsFromMotion(children[i].motion, clips, visitedTrees);
                }
            }
        }

        private static void ScanClip(AnimationClip clip, Transform avatarRoot, TexZeroAvatarGuardScanResult result)
        {
            EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            for (int i = 0; i < objBindings.Length; i++)
            {
                EditorCurveBinding b = objBindings[i];
                if (string.IsNullOrEmpty(b.propertyName)) continue;
                Match m = MaterialSlotRegex.Match(b.propertyName);
                if (!m.Success) continue;

                int slotIdx = int.Parse(m.Groups[1].Value);
                Renderer r = ResolveRenderer(avatarRoot, b.path, b.type);
                if (r == null) continue;

                Material[] mats = r.sharedMaterials;
                if (mats != null && slotIdx >= 0 && slotIdx < mats.Length && mats[slotIdx] != null)
                {
                    TexZeroMaterialGuardInfo info = GetOrCreate(result, mats[slotIdx]);
                    TexZeroGuardPolicy.RecordAnimatedBinding(info, clip.name, b.propertyName, isObjectReferenceCurve: true);
                }

                // Also mark any replacement materials referenced in the PPtr keyframes
                ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                if (keys != null)
                {
                    for (int k = 0; k < keys.Length; k++)
                    {
                        if (keys[k].value is Material swapMat)
                        {
                            TexZeroMaterialGuardInfo swapInfo = GetOrCreate(result, swapMat);
                            TexZeroGuardPolicy.RecordAnimatedBinding(swapInfo, clip.name, b.propertyName, isObjectReferenceCurve: true);
                        }
                    }
                }
            }

            EditorCurveBinding[] floatBindings = AnimationUtility.GetCurveBindings(clip);
            for (int i = 0; i < floatBindings.Length; i++)
            {
                EditorCurveBinding b = floatBindings[i];
                if (string.IsNullOrEmpty(b.propertyName) || !b.propertyName.StartsWith("material.", StringComparison.Ordinal))
                    continue;

                Renderer r = ResolveRenderer(avatarRoot, b.path, b.type);
                if (r == null) continue;

                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int sm = 0; sm < mats.Length; sm++)
                {
                    if (mats[sm] == null) continue;
                    TexZeroMaterialGuardInfo info = GetOrCreate(result, mats[sm]);
                    TexZeroGuardPolicy.RecordAnimatedBinding(info, clip.name, b.propertyName, isObjectReferenceCurve: false);
                }
            }
        }

        private static Renderer ResolveRenderer(Transform root, string path, Type bindingType)
        {
            Transform target = string.IsNullOrEmpty(path) ? root : root.Find(path);
            if (target == null) return null;
            if (bindingType != null && typeof(Renderer).IsAssignableFrom(bindingType))
            {
                var typed = target.GetComponent(bindingType) as Renderer;
                if (typed != null) return typed;
            }
            return target.GetComponent<Renderer>();
        }

        private static TexZeroMaterialGuardInfo GetOrCreate(TexZeroAvatarGuardScanResult result, Material mat)
        {
            if (!result.MaterialGuards.TryGetValue(mat, out TexZeroMaterialGuardInfo info))
            {
                info = new TexZeroMaterialGuardInfo();
                result.MaterialGuards[mat] = info;
            }
            return info;
        }
    }
}
