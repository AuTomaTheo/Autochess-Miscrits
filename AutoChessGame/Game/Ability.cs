using System.Text.Json.Serialization;

namespace AutoChessGame.Game;

/// <summary>
/// Ability type for combat: Damage, Buff, Debuff, AOE, Summon.
/// </summary>
public enum AbilityType
{
    Damage,
    Buff,
    Debuff,
    AOE,
    Summon
}

/// <summary>
/// Data-driven ability definition loaded from abilities.json.
/// type: Damage | Buff | Debuff | AOE | Summon.
/// target: self | ally | enemy.
/// value: damage amount, buff/debuff strength, etc.
/// durationSeconds: for Buff/Debuff. radius: for AOE.
/// </summary>
public class Ability
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("type")]
    public AbilityType Type { get; set; }

    [JsonPropertyName("target")]
    public string Target { get; set; } = "enemy"; // self | ally | enemy

    [JsonPropertyName("value")]
    public float Value { get; set; }

    [JsonPropertyName("durationSeconds")]
    public float DurationSeconds { get; set; }

    [JsonPropertyName("radius")]
    public float Radius { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}
