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

            var controllerEntries = new List<(RuntimeAnimatorController controller, Transform pathRoot)>();
            var uniqueControllers = new HashSet<RuntimeAnimatorController>();
            var uniqueClips = new HashSet<AnimationClip>();

            CollectControllersFromAvatar(avatarRoot, controllerEntries, uniqueControllers);
            result.ScannedControllers = uniqueControllers.Count;

            Transform rootT = avatarRoot.transform;
            var scannedPairs = new HashSet<(AnimationClip, Transform)>();

            for (int c = 0; c < controllerEntries.Count; c++)
            {
                RuntimeAnimatorController rac = controllerEntries[c].controller;
                Transform pathRoot = controllerEntries[c].pathRoot != null ? controllerEntries[c].pathRoot : rootT;
                if (rac == null) continue;

                var localClips = new HashSet<AnimationClip>();
                CollectClipsFromController(rac, localClips);

                foreach (AnimationClip clip in localClips)
                {
                    if (clip == null) continue;
                    uniqueClips.Add(clip);
                    if (scannedPairs.Add((clip, pathRoot)))
                    {
                        ScanClip(clip, pathRoot, rootT, result);
                    }
                }
            }
            result.ScannedClips = uniqueClips.Count;

            return result;
        }

        private static void AddControllerEntry(
            RuntimeAnimatorController rac,
            Transform pathRoot,
            List<(RuntimeAnimatorController controller, Transform pathRoot)> entries,
            HashSet<RuntimeAnimatorController> uniqueControllers)
        {
            if (rac == null) return;
            uniqueControllers.Add(rac);
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].controller == rac && entries[i].pathRoot == pathRoot)
                    return;
            }
            entries.Add((rac, pathRoot));
        }

        private static void CollectControllersFromAvatar(
            GameObject avatarRoot,
            List<(RuntimeAnimatorController controller, Transform pathRoot)> entries,
            HashSet<RuntimeAnimatorController> uniqueControllers)
        {
            Transform rootT = avatarRoot.transform;

            // 1. All Animator components under avatar (resolve relative to that Animator's own transform)
            Animator[] animators = avatarRoot.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null && animators[i].runtimeAnimatorController != null)
                    AddControllerEntry(animators[i].runtimeAnimatorController, animators[i].transform, entries, uniqueControllers);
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
                    ExtractVrcLayerControllers(c, t, "baseAnimationLayers", rootT, entries, uniqueControllers);
                    ExtractVrcLayerControllers(c, t, "specialAnimationLayers", rootT, entries, uniqueControllers);
                }
                else if (fullName == "nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator")
                {
                    RuntimeAnimatorController rac = ExtractMemberController(c, t, "animator");
                    if (rac != null)
                    {
                        Transform maPathRoot = ResolveModularAvatarMergeAnimatorPathRoot(c, t, rootT);
                        AddControllerEntry(rac, maPathRoot, entries, uniqueControllers);
                    }
                }
            }
        }

        private static Transform ResolveModularAvatarMergeAnimatorPathRoot(Component maComp, Type type, Transform avatarRoot)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                // ModularAvatarMergeAnimator.pathMode: Relative (0) vs Absolute (1)
                FieldInfo pmField = type.GetField("pathMode", flags);
                if (pmField != null)
                {
                    object pmVal = pmField.GetValue(maComp);
                    if (pmVal != null && string.Equals(pmVal.ToString(), "Absolute", StringComparison.OrdinalIgnoreCase))
                        return avatarRoot;
                }

                // Check relativePathRoot (AvatarObjectReference) if set
                FieldInfo relField = type.GetField("relativePathRoot", flags);
                if (relField != null)
                {
                    object relObj = relField.GetValue(maComp);
                    if (relObj != null)
                    {
                        MethodInfo getMethod = relObj.GetType().GetMethod("Get", new[] { typeof(Component) });
                        if (getMethod != null && getMethod.Invoke(relObj, new object[] { maComp }) is GameObject targetGo && targetGo != null)
                            return targetGo.transform;
                    }
                }
                return maComp.transform;
            }
            catch
            {
                return avatarRoot;
            }
        }

        private static void ExtractVrcLayerControllers(
            Component descriptor,
            Type type,
            string fieldName,
            Transform avatarRoot,
            List<(RuntimeAnimatorController controller, Transform pathRoot)> entries,
            HashSet<RuntimeAnimatorController> uniqueControllers)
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
                    if (rac != null) AddControllerEntry(rac, avatarRoot, entries, uniqueControllers);
                }
            }
        }

        private static RuntimeAnimatorController ExtractMemberController(Component comp, Type type, string memberName)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            FieldInfo fi = type.GetField(memberName, flags);
            if (fi != null && fi.GetValue(comp) is RuntimeAnimatorController racF)
                return racF;
            PropertyInfo pi = type.GetProperty(memberName, flags);
            if (pi != null && pi.GetValue(comp) is RuntimeAnimatorController racP)
                return racP;
            return null;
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

        private static void ScanClip(AnimationClip clip, Transform pathRoot, Transform avatarRoot, TexZeroAvatarGuardScanResult result)
        {
            EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            for (int i = 0; i < objBindings.Length; i++)
            {
                EditorCurveBinding b = objBindings[i];
                if (string.IsNullOrEmpty(b.propertyName)) continue;

                Match m = MaterialSlotRegex.Match(b.propertyName);
                if (m.Success)
                {
                    int slotIdx = int.Parse(m.Groups[1].Value);
                    Renderer r = ResolveRendererWithFallback(pathRoot, avatarRoot, b.path, b.type);
                    if (r != null)
                    {
                        Material[] mats = r.sharedMaterials;
                        if (mats != null && slotIdx >= 0 && slotIdx < mats.Length && mats[slotIdx] != null)
                        {
                            TexZeroMaterialGuardInfo info = GetOrCreate(result, mats[slotIdx]);
                            TexZeroGuardPolicy.RecordAnimatedBinding(info, clip.name, b.propertyName, isObjectReferenceCurve: true);
                        }
                    }

                    // ALWAYS mark any replacement materials referenced in PPtr keyframes (even if path target is moved/reparented)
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
                    continue;
                }

                // Also detect PPtrCurve texture swaps on material properties (e.g. material._MainTex)
                if (b.propertyName.StartsWith("material.", StringComparison.Ordinal))
                {
                    Renderer r = ResolveRendererWithFallback(pathRoot, avatarRoot, b.path, b.type);
                    if (r == null) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats == null) continue;
                    for (int sm = 0; sm < mats.Length; sm++)
                    {
                        if (mats[sm] == null) continue;
                        TexZeroMaterialGuardInfo info = GetOrCreate(result, mats[sm]);
                        TexZeroGuardPolicy.RecordAnimatedBinding(info, clip.name, b.propertyName, isObjectReferenceCurve: true);
                    }
                }
            }

            EditorCurveBinding[] floatBindings = AnimationUtility.GetCurveBindings(clip);
            for (int i = 0; i < floatBindings.Length; i++)
            {
                EditorCurveBinding b = floatBindings[i];
                if (string.IsNullOrEmpty(b.propertyName) || !b.propertyName.StartsWith("material.", StringComparison.Ordinal))
                    continue;

                Renderer r = ResolveRendererWithFallback(pathRoot, avatarRoot, b.path, b.type);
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

        private static Renderer ResolveRendererWithFallback(Transform primaryRoot, Transform avatarRoot, string path, Type bindingType)
        {
            Renderer r = ResolveRenderer(primaryRoot, path, bindingType);
            if (r != null) return r;
            if (avatarRoot != null && avatarRoot != primaryRoot)
                return ResolveRenderer(avatarRoot, path, bindingType);
            return null;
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
