using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace Anatomy.EditorTools
{
    public static class AnatomyGeneratorMathValidation
    {
        public static void Run()
        {
            string root=Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
            using var generator=AnatomyAgeGenerator.Parse(File.ReadAllBytes(Path.Combine(root,"math-fixture.axg")));
            generator.InitializeGpu();float worst=0;int checks=0;
            foreach(float age in new[]{21f,25.125f,29f,32.75f,37f})
            {
                generator.EvaluateGpu(age);
                var reference=generator.EvaluateCpu(age);
                var request=AsyncGPUReadback.Request(generator.Flow,0);request.WaitForCompletion();
                if(request.hasError)throw new Exception("Flow GPU readback failed");
                float error=0;int seen=0;
                for(int layer=0;layer<request.layerCount;layer++)
                {
                    var data=request.GetData<Vector4>(layer);
                    for(int i=0;i<data.Length;i++){error=Mathf.Max(error,Vector3.Distance(reference[seen++],(Vector3)data[i]));checks++;}
                }
                if(seen!=reference.Length)throw new Exception("Incomplete GPU volume readback");
                if(error>.0001f)throw new Exception("GPU flow disagrees with CPU: "+error);
                worst=Mathf.Max(worst,error);
            }
            File.WriteAllText(Path.Combine(root,"math-validation.json"),"{\"passed\":true,\"checks\":"+checks+",\"maxError\":"+worst.ToString(System.Globalization.CultureInfo.InvariantCulture)+"}");
            Debug.Log("[AnatomyGeneratorMathValidation] PASS "+checks+" samples; maximum error "+worst);
        }
    }
}
