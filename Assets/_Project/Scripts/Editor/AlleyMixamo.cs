using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace ApexSingularity.EditorTools
{
    /// <summary>
    /// Gives one character his own Mixamo clip (patch 31): Raaid walks with Anim_Raaid_Walk, the thief runs with Anim_Thief_Run.
    /// Everyone still shares AC_Mannequin. An Animator Override Controller swaps just one clip for just one person.
    /// The files have no mesh, only movement, so they play on the existing Humanoid bodies.
    /// </summary>
    public static class AlleyMixamo
    {
        private const string Folder = "Assets/ThirdParty/Mixamo/Animations";
        private const string OverrideFolder = "Assets/_Project/Art/Animations";

        public static void UseRaaidWalk(GameObject body, AnimatorController controller)
        {
            Swap(body, controller, "Walk_Loop", Folder + "/Anim_Raaid_Walk.fbx", "Raaid_Walk", OverrideFolder + "/AOC_Raaid.overrideController");
        }

        public static void UseThiefRun(Transform thiefRoot, AnimatorController controller)
        {
            Animator animator = thiefRoot.GetComponentInChildren<Animator>();
            if (animator == null) return; // capsule fallback
            Swap(animator.gameObject, controller, "Sprint_Loop", Folder + "/Anim_Thief_Run.fbx", "Thief_Run", OverrideFolder + "/AOC_Thief.overrideController");
        }

        private static void Swap(GameObject body, AnimatorController controller, string replaced, string path, string clipName, string overridePath)
        {
            Animator animator = body != null ? body.GetComponent<Animator>() : null;
            if (animator == null || controller == null) return;

            AnimationClip original = null;
            foreach (AnimationClip clip in controller.animationClips)
            {
                if (clip.name == replaced) original = clip;
            }
            AnimationClip mixamo = Import(path, clipName);
            if (original == null || mixamo == null)
            {
                Debug.LogWarning("[AlleyMixamo] " + clipName + " is not used, " + replaced + " stays.");
                return;
            }

            AnimatorOverrideController overrides = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(overridePath);
            if (overrides == null)
            {
                overrides = new AnimatorOverrideController(controller);
                AssetDatabase.CreateAsset(overrides, overridePath);
            }
            overrides.runtimeAnimatorController = controller;
            overrides[original] = mixamo;
            EditorUtility.SetDirty(overrides);
            animator.runtimeAnimatorController = overrides;

            Debug.Log("[AlleyMixamo] " + clipName + ": " + mixamo.length.ToString("0.00") + " s per loop, its own forward speed "
                + mixamo.averageSpeed.z.ToString("0.00") + " m/s (0 means it was downloaded In Place).");
        }

        // Sets the file up (Humanoid, one looping clip with a clear name) and returns the clip.
        private static AnimationClip Import(string path, string clipName)
        {
            FileInfo file = new FileInfo(path);
            if (!file.Exists || file.Length < 2000)
            {
                Debug.LogWarning("[AlleyMixamo] " + path + " is missing or is only a Git LFS pointer. Run: git lfs pull");
                return null;
            }

            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) return null;

            if (importer.animationType != ModelImporterAnimationType.Human
                || importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel
                || !importer.importAnimation)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.importAnimation = true;
                importer.SaveAndReimport();
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length != 1 || clips[0].name != clipName)
            {
                clips = importer.defaultClipAnimations;
                if (clips == null || clips.Length == 0)
                {
                    Debug.LogWarning("[AlleyMixamo] No animation inside " + path);
                    return null;
                }
                ModelImporterClipAnimation clip = clips[0];
                clip.name = clipName;
                clip.loopTime = true;
                clip.loopPose = true;
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.keepOriginalPositionY = false;
                clip.heightFromFeet = true;
                // Not baked: forward travel becomes root motion, which the Animator ignores (applyRootMotion is off).
                // So the body stays where the director puts it, whether or not "In Place" was ticked on Mixamo.
                clip.lockRootPositionXZ = false;
                importer.clipAnimations = new[] { clip };
                importer.SaveAndReimport();
            }

            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                AnimationClip found = asset as AnimationClip;
                if (found != null && found.name == clipName)
                {
                    if (found.humanMotion) return found;
                    Debug.LogWarning("[AlleyMixamo] " + path + " did not import as Humanoid. Check its Rig tab.");
                }
            }
            return null;
        }
    }
}
