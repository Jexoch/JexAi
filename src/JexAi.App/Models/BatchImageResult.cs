using JexAi.Core.Models;

namespace JexAi.App.Models;

public sealed record BatchImageResult(
    string FilePath,
    string FileName,
    int ImageWidth,
    int ImageHeight,
    DefectSummary? Summary,
    bool UsedTiling,
    int TileCount,
    string? ErrorMessage)
{
    public bool IsError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasDefects => Summary?.HasDefects == true;
    public int TotalDefects => Summary?.TotalDefects ?? 0;
    public string Status => IsError ? "Error" : (Summary?.Status ?? "Error");
}
