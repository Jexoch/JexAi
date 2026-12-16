using System;
using System.Collections.Generic;
using System.Text;
using JexAi.Core.Models;
using JexAi.Core.Preprocessing;
using Microsoft.ML.OnnxRuntime.Tensors;


namespace JexAi.Core.Postprocessing;

public class YoloPostProcessor
{
    private static readonly string[] ClassNames = ["crack", "dent", "missing-head", "paint-off", "scratch"];

    public List<DetectionResult> ParseCandidates(Tensor<float> output, PreprocessResult prep, float confidenceThreshold = 0.298f)
    {
        var results = new List<DetectionResult>();
        int numDetections = output.Dimensions[2];
        for (int i = 0; i < numDetections; i++)
        {
            float bestScore = 0f;
            int bestClassId = -1;
            for (int c = 0; c < ClassNames.Length; c++)
            {
                float score = output[0, 4 + c, i];
                if (score > bestScore)
                {
                    bestScore = score;
                    bestClassId = c;
                }
            }

            if (bestScore < confidenceThreshold)
            {
                continue;
            }
            float cx = output[0, 0, i];
            float cy = output[0, 1, i];
            float w = output[0, 2, i];
            float h = output[0, 3, i];
            float x1 = cx - w / 2f;
            float y1 = cy - h / 2f;
            float x2 = cx + w / 2f;
            float y2 = cy + h / 2f;
            x1 = Math.Clamp((x1 - prep.PadX) / prep.Scale, 0f, prep.OriginalWidth);
            y1 = Math.Clamp((y1 - prep.PadY) / prep.Scale, 0f, prep.OriginalHeight);
            x2 = Math.Clamp((x2 - prep.PadX) / prep.Scale, 0f, prep.OriginalWidth);
            y2 = Math.Clamp((y2 - prep.PadY) / prep.Scale, 0f, prep.OriginalHeight);
            results.Add(new DetectionResult(bestClassId, ClassNames[bestClassId], bestScore, x1, y1, x2, y2));
        }
        return results;
    }

    public float CalculateIoU(DetectionResult a, DetectionResult b)
    {
        var interX1 = Math.Max(a.X1, b.X1);
        var interY1 = Math.Max(a.Y1, b.Y1);
        var interX2 = Math.Min(a.X2, b.X2);
        var interY2 = Math.Min(a.Y2, b.Y2);
        var interW = Math.Max(0f, interX2 - interX1);
        var interH = Math.Max(0f, interY2 - interY1);
        var intersection = interW * interH;
        var union = a.Area + b.Area - intersection;
        if (union <= 0f)
        {
            return 0f;
        }
        return intersection / union;
    }

    public List<DetectionResult> ApplyNms(List<DetectionResult> candidates, float iouThreshold = 0.45f)
    {
        var sortedCandidates = candidates.OrderByDescending(c => c.Confidence).ToList();
        var kept = new List<DetectionResult>();
        foreach (var candidate in sortedCandidates)
        {
            bool shouldKeep = true;
            foreach (var keptCandidate in kept)
            {
                if (candidate.ClassId == keptCandidate.ClassId && CalculateIoU(candidate, keptCandidate) >= iouThreshold)
                {
                    shouldKeep = false;
                    break;
                }
            }
            if (shouldKeep)
            {
                kept.Add(candidate);
            }
        }

        return kept;
    }

    public List<DetectionResult> Process(Tensor<float> output, PreprocessResult prep, float confidenceThreshold = 0.298f, float iouThreshold = 0.45f)
    {
        var candidates = ParseCandidates(output, prep, confidenceThreshold);
        var finalResults = ApplyNms(candidates, iouThreshold);
        return finalResults;
    }
}
