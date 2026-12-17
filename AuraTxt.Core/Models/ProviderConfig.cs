namespace AuraTxt.Core.Models;

public class ProviderConfig
{
    public string           DisplayName { get; set; } = "";
    public string           BaseUrl     { get; set; } = "";
    public string           ApiKey      { get; set; } = "";
    // Explicit; no URL sniffing. Valid: "openai_compatible" | "gemini_native"
    public string           AdapterType { get; set; } = "openai_compatible";
    public List<ModelEntry> Models      { get; set; } = new();

    /// Same comparison ResolveModel uses: a second entry with this name could never be
    /// selected (refs are providerId/TargetModel), and deleting by name removed both.
    public bool HasModel(string targetModel) => Models.Any(m => m.TargetModel == targetModel);

    /// Model names that appear more than once (reported by doctor).
    public List<string> DuplicateModels() =>
        Models.GroupBy(m => m.TargetModel).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
}
