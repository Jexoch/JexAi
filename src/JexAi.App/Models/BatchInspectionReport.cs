namespace JexAi.App.Models;

public sealed record BatchInspectionReport(
    string FolderPath,
    DateTime GeneratedAtLocal,
    bool DeepScanEnabled,
    double TotalElapsedMs,
    IReadOnlyList<BatchImageResult> Items,
    bool WasCancelled = false)
{
    public int TotalImages => Items.Count;
    public int InspectRequiredCount => Items.Count(i => !i.IsError && i.HasDefects);
    public int PassCount => Items.Count(i => !i.IsError && !i.HasDefects);
    public int ErrorCount => Items.Count(i => i.IsError);
    public int TotalDefects => Items.Sum(i => i.TotalDefects);

    public IReadOnlyDictionary<string, int> CountsByClass => AggregateCountsByClass();

    private Dictionary<string, int> AggregateCountsByClass()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (BatchImageResult item in Items)
        {
            if (item.IsError || item.Summary is null)
            {
                continue;
            }

            foreach (KeyValuePair<string, int> kvp in item.Summary.CountsByClass)
            {
                counts[kvp.Key] = counts.TryGetValue(kvp.Key, out int existing)
                    ? existing + kvp.Value
                    : kvp.Value;
            }
        }

        return counts;
    }
}
