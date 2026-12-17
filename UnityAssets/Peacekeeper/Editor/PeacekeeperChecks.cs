using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Peacekeeper.Editor
{
    /// <summary>Offline checks of the built weapon prefab, run headless:
    /// Unity -batchmode -quit -projectPath UnityProject -executeMethod Peacekeeper.Editor.PeacekeeperChecks.MagazinePoseBatch</summary>
    public static class PeacekeeperChecks
    {
        /// <summary>Where every clip of the controller puts the magazine slot, against the prefab's rest pose (the idle):
        /// a clip that turns it shows another gun's magazine out of the well.</summary>
        public static void MagazinePoseBatch()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PeacekeeperImporter.WeaponPrefabPath);
            GameObject go = Object.Instantiate(prefab);
            try
            {
                Transform weapon = go.GetComponentsInChildren<Transform>(true).First(t => t.name == "weapon");
                Transform slot = go.GetComponentsInChildren<Transform>(true).First(t => t.name == "mod_magazine");
                Vector3 restPos = weapon.InverseTransformPoint(slot.position);
                Quaternion restRot = Quaternion.Inverse(weapon.rotation) * slot.rotation;
                Debug.Log($"[Peacekeeper] Check: rest mod_magazine {restPos * 100f} cm, {restRot.eulerAngles}");
                var animator = go.GetComponent<Animator>();
                foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips.Distinct().OrderBy(c => c.name))
                {
                    clip.SampleAnimation(go, 0f);
                    Vector3 p = weapon.InverseTransformPoint(slot.position);
                    Quaternion r = Quaternion.Inverse(weapon.rotation) * slot.rotation;
                    float turn = Quaternion.Angle(r, restRot), off = (p - restPos).magnitude * 100f;
                    if (turn > 2f || off > 1f)
                        Debug.Log($"[Peacekeeper] Check: {clip.name} moves mod_magazine {off:F1} cm, turns it {turn:F0} degrees ({r.eulerAngles})");
                }
                Debug.Log("[Peacekeeper] Check: magazine pose done");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
