using System.Text.Json.Serialization;

namespace AutoChessGame.Game;

/// <summary>
/// Trait (synergy) definition. key = "element" or "species", value = e.g. "Fire", "Beast".
/// Thresholds = required counts; effects = one per threshold.
/// </summary>
public class Trait
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("key")]
    public string Key { get; set; } = "element"; // "element" | "species"

    [JsonPropertyName("value")]
    public string Value { get; set; } = "";

    [JsonPropertyName("thresholds")]
    public int[] Thresholds { get; set; } = Array.Empty<int>();

    [JsonPropertyName("effects")]
    public TraitEffect[] Effects { get; set; } = Array.Empty<TraitEffect>();
}
