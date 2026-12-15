namespace JexAi.App.Models;

public sealed record BatchScanProgress(
    int CompletedCount,
    int TotalCount,
    string CurrentFileName,
    BatchImageResult? LatestResult);
