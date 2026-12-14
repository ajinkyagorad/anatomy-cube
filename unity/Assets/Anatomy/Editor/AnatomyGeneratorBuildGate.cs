using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
namespace Anatomy.EditorTools
{
    /// <summary>Keep rejected research fits and the editor fixture out of player builds.</summary>
    public sealed class AnatomyGeneratorBuildGate : IPreprocessBuildWithReport
    {
        public int callbackOrder=>-100;
        internal static bool BuildingCubeOnly { get; set; }
        [Serializable] sealed class Gate {public bool passed;public float fp16MinimumJacobian;public float[] meanDice,minimumTissueDice;}
        [Serializable] sealed class ManifestGate {public Gate generatorValidation;}
        public void OnPreprocessBuild(BuildReport report)
        {
            // The Cube-only Android stage excludes the other viewer's development library.
            // If any part of that library is staged, always require the complete validation.
            if (BuildingCubeOnly && !Directory.Exists(Path.Combine(Application.streamingAssetsPath, "anatomy-development")))
                return;
            var root=Path.Combine(Application.streamingAssetsPath,AnatomyDevelopmentData.Root);
            string text=File.ReadAllText(Path.Combine(root,"manifest.json"));
            var manifest=JsonUtility.FromJson<DevelopmentManifest>(text);
            AnatomyDevelopmentData.Validate(manifest);
            var gate=JsonUtility.FromJson<ManifestGate>(text).generatorValidation;
            if(gate==null||!gate.passed||gate.fp16MinimumJacobian<=0||gate.meanDice?.Length!=2||gate.minimumTissueDice?.Length!=2)
                throw new BuildFailedException("Development generator has not passed its anatomical and quantization gates.");
            for(int i=0;i<2;i++)if(gate.meanDice[i]<.90f||gate.minimumTissueDice[i]<.75f)
                throw new BuildFailedException("Development generator held-out accuracy is below the release threshold.");
            if(Directory.GetFiles(root,"week-*.axf").Length!=0)
                throw new BuildFailedException("Remove the weekly mesh bank before packaging the compact generator.");
            foreach(var file in new[]{manifest.canonical,manifest.generator})
            {
                string path=Path.Combine(root,file.file);
                using var stream=File.OpenRead(path);using var sha=SHA256.Create();
                string hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
                if(stream.Length!=file.bytes||hash!=file.sha256)throw new BuildFailedException("Generator asset checksum mismatch: "+file.file);
            }
        }
    }
}
