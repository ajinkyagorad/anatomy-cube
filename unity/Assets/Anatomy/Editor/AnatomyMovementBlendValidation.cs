using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>Actual bounded Blend endpoint regression; no copied weight math or hardware FPS claim.</summary>
    public static class AnatomyMovementBlendValidation
    {
        [Serializable] sealed class Sample { public float lower, upper, input, output; public bool passed; }
        [Serializable] sealed class Check { public string name; public bool passed; }
        [Serializable] sealed class Report
        {
            public bool passed, physicalQuestTested, hardwareFpsMeasured;
            public string error, scope = "Actual producer endpoints/near-endpoint counterexamples; full-body fidelity is a separate existing suite";
            public List<Sample> samples = new List<Sample>();
            public List<Check> checks = new List<Check>();
        }
        public static void Run()
        {
            string directory = Environment.GetEnvironmentVariable("ANATOMY_MOVEMENT_BLEND_EVIDENCE");
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidOperationException("Unique blend evidence directory required.");
            Directory.CreateDirectory(directory);
            string output = Path.Combine(directory, "movement-blend-validation.json");
            if (File.Exists(output)) throw new InvalidOperationException("Preserve prior blend evidence; choose a fresh directory.");
            var report = new Report();
            void Require(bool passed, string name)
            {
                report.checks.Add(new Check { name = name, passed = passed });
                if (!passed) throw new InvalidOperationException(name);
            }
            try
            {
                var method = typeof(AnatomyMovementBodyView).GetMethod("Blend", BindingFlags.Static | BindingFlags.NonPublic);
                Require(method != null, "The actual body weight producer is resolved");
                float Blend(float value, float lower, float upper) => (float)method.Invoke(null, new object[] { value, lower, upper });
                float[] normalized = { -1, 0, .000001f, .25f, .5f, .75f,
                    BitConverter.ToSingle(BitConverter.GetBytes(0x3f7ff4b1), 0),
                    BitConverter.ToSingle(BitConverter.GetBytes(0x3f7ff4b2), 0),
                    BitConverter.ToSingle(BitConverter.GetBytes(0x3f7ff4b3), 0), .999999f, 1, 2 };
                // Include an actual authored source shoulder interval and a shifted interval:
                // the cases exercise InverseLerp and actual producer output, not a duplicate cubic.
                Vector2[] intervals = { new Vector2(0, 1), new Vector2(1.10f, 1.22f), new Vector2(-.035f, .10f) };
                foreach (var interval in intervals)
                {
                    foreach (float t in normalized)
                    {
                        float input = interval.x + (interval.y - interval.x) * t;
                        float value = Blend(input, interval.x, interval.y);
                        bool valid = float.IsFinite(value) && value >= 0 && value <= 1 && 1 - value >= 0;
                        report.samples.Add(new Sample { lower = interval.x, upper = interval.y, input = input, output = value, passed = valid });
                        Require(valid, "Actual producer is finite/in-range with nonnegative complement for sample " + report.samples.Count);
                    }
                    Require(Blend(interval.x, interval.x, interval.y) == 0, "Exact lower endpoint " + interval);
                    Require(Blend(interval.y, interval.x, interval.y) == 1, "Exact upper endpoint " + interval);
                    Require(Mathf.Abs(Blend((interval.x + interval.y) * .5f, interval.x, interval.y) - .5f) < .00001f, "Intended midpoint interpolation retained " + interval);
                }
                report.passed = true;
                Debug.Log("[AnatomyMovementBlendValidation] PASS " + report.checks.Count + " bounded actual producer checks");
            }
            catch (Exception exception) { report.error = exception.ToString(); throw; }
            finally { File.WriteAllText(output, JsonUtility.ToJson(report, true)); }
        }
    }
}
