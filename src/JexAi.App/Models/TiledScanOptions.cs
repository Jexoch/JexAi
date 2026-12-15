namespace JexAi.App.Models;

public sealed record TiledScanOptions(
    int TileSize = 640,
    float OverlapRatio = 0.20f,
    int MinDimensionForTiling = 960,
    bool IncludeFullImagePass = true,
    float ConfidenceThreshold = 0.344f,
    float IouThreshold = 0.45f,
    float ContainmentThreshold = 0.80f);
