using System;
using System.Collections.Generic;
using System.Text;

namespace JexAi.Core.Models
{
    public sealed class DefectSummary
    {
        public IReadOnlyList<DetectionResult> Detections { get; }
        public IReadOnlyDictionary<string, int> CountsByClass { get; }
        public double InferenceTimeMs { get; }

        private DefectSummary(IReadOnlyList<DetectionResult> detections, IReadOnlyDictionary<string, int> countsByClass, double inferenceTimeMs)
        {
            Detections = detections;
            CountsByClass = countsByClass;
            InferenceTimeMs = inferenceTimeMs;
        }
        public int TotalDefects => Detections.Count;
        public bool HasDefects => TotalDefects > 0;
        public string Status => HasDefects ? "Inspect Required" : "Pass";

        public static DefectSummary Create(IReadOnlyList<DetectionResult> detections, double inferenceTimeMs)
        {
            var countsByClass = detections.GroupBy(d => d.ClassName).ToDictionary(g => g.Key, g => g.Count());
            return new DefectSummary(detections, countsByClass, inferenceTimeMs);
        }
    }
}
