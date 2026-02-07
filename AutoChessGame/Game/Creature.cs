using System.Text.Json.Serialization;

namespace AutoChessGame.Game;

/// <summary>
/// Data-driven creature definition loaded from creatures.json.
/// Schema: id, name, element, species, rarity, starLevel, health, attack, defense, attackSpeed, abilityId, modelPath, animationSet.
/// </summary>
public class Creature
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("element")]
    public string Element { get; set; } = "";

    [JsonPropertyName("species")]
    public string Species { get; set; } = "";

    [JsonPropertyName("rarity")]
    public int Rarity { get; set; }

    [JsonPropertyName("starLevel")]
    public int StarLevel { get; set; }

    [JsonPropertyName("health")]
    public int Health { get; set; }

    [JsonPropertyName("attack")]
    public int Attack { get; set; }

    [JsonPropertyName("defense")]
    public int Defense { get; set; }

    [JsonPropertyName("attackSpeed")]
    public float AttackSpeed { get; set; }

    [JsonPropertyName("abilityId")]
    public string AbilityId { get; set; } = "";

    [JsonPropertyName("modelPath")]
    public string ModelPath { get; set; } = "placeholder";

    [JsonPropertyName("animationSet")]
    public string AnimationSet { get; set; } = "default";
}
