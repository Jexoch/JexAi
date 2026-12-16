using System.Diagnostics;
using JexAi.Core.Models;
using JexAi.Core.Postprocessing;
using JexAi.Core.Preprocessing;
using Microsoft.ML.OnnxRuntime;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace JexAi.Core.Inference;

public class AircraftDefectScanner : IDisposable
{
    private readonly string _modelPath;
    private readonly InferenceSession _session;
    private readonly YoloPostProcessor _postProcessor = new YoloPostProcessor();
    private readonly YoloPreProcessor _preProcessor = new YoloPreProcessor();

    public AircraftDefectScanner(string modelPath)
    {
        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException("ONNX model file not found.", modelPath);
        }
        _modelPath = modelPath;
        _session = new InferenceSession(_modelPath);
    }

    public DefectSummary Detect(Image<Rgb24> image, float confidenceThreshold = 0.298f, float iouThreshold = 0.45f)
    {
        var sw = Stopwatch.StartNew();
        var prep = _preProcessor.Process(image);
        var inputs = new List<NamedOnnxValue>();
        inputs.Add(NamedOnnxValue.CreateFromTensor("images", prep.Tensor));
        using var results = _session.Run(inputs);
        var output = results.First().AsTensor<float>();
        var detections = _postProcessor.Process(output, prep, confidenceThreshold, iouThreshold);

        sw.Stop();
        return DefectSummary.Create(detections, sw.ElapsedMilliseconds);
    }
    public DefectSummary Detect(string imagePath, float confidenceThreshold = 0.298f, float iouThreshold = 0.45f)
    {
        using var image = Image.Load<Rgb24>(imagePath);
        return Detect(image, confidenceThreshold, iouThreshold);
    }

    public void Dispose()
    {
        _session.Dispose();
    }
}
