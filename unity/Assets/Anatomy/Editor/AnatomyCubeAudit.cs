using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>
    /// Lists every enabled behaviour in the cube scene that can move the XR rig or grab
    /// things on its own: XRI locomotion providers, the body transformer, interactors.
    /// cube_unity.sh method Anatomy.EditorTools.AnatomyCubeAudit.Run
    /// </summary>
    public static class AnatomyCubeAudit
    {
        static readonly string[] Words = { "Provider", "Locomotion", "Mediator", "BodyTransformer", "Interactor", "Climb", "Gravity", "Jump", "CharacterController" };

        public static void Run()
        {
            var scene = EditorSceneManager.OpenScene(AnatomySceneBuilder.CubeScenePath, OpenSceneMode.Single);
            int n = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var b in root.GetComponentsInChildren<Behaviour>(true))
                {
                    if (b == null) continue;
                    string t = b.GetType().Name;
                    if (!Words.Any(w => t.Contains(w))) continue;
                    n++;
                    Debug.Log($"[CubeAudit] {(b.isActiveAndEnabled || (b.enabled && b.gameObject.activeInHierarchy) ? "ACTIVE  " : "inactive")} {t} on '{Path(b.transform)}'");
                }
            Debug.Log($"[CubeAudit] {n} rig behaviours listed");
        }

        static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;
    }
}
