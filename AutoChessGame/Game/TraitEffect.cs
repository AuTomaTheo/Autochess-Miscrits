using System.Text.Json.Serialization;

namespace AutoChessGame.Game;

/// <summary>Effect applied when a trait threshold is met (e.g. +10% attack, +200 HP).</summary>
public class TraitEffect
{
    [JsonPropertyName("attackPercent")]
    public int AttackPercent { get; set; }

    [JsonPropertyName("defenseFlat")]
    public int DefenseFlat { get; set; }

    [JsonPropertyName("healthFlat")]
    public int HealthFlat { get; set; }

    [JsonPropertyName("burnDamage")]
    public int BurnDamage { get; set; }
}
