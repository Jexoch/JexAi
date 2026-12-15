using JexAi.Core.Models;

namespace JexAi.App.Models;

public sealed record TiledScanResult(DefectSummary Summary, bool UsedTiling, int TileCount);
