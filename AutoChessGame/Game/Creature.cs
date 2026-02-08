using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace AutoChessGame.Game;

/// <summary>Per-star evolution: display name and model (e.g. 1★ Flue, 2★ Chimney, 3★ Firebrawl for Fire Salamander).</summary>
public class EvolutionStage
{
    [JsonPropertyName("starLevel")]
    public int StarLevel { get; set; }
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("modelPath")]
    public string ModelPath { get; set; } = "placeholder";
}

/// <summary>
/// Data-driven creature definition loaded from creatures.json.
/// Schema: id, name, element, species, rarity, starLevel, health, attack, defense, attackSpeed, abilityId, modelPath, animationSet.
/// Optional evolutions: per-star name and model (e.g. Fire Salamander → Flue / Chimney / Firebrawl).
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

    /// <summary>Optional per-star evolution names and models. When set, GetDisplayName/GetModelPath use these.</summary>
    [JsonPropertyName("evolutions")]
    public List<EvolutionStage>? Evolutions { get; set; }

    /// <summary>Display name at given star level (evolution name if defined, else base Name).</summary>
    public string GetDisplayName(int starLevel)
    {
        var stage = Evolutions?.FirstOrDefault(e => e.StarLevel == starLevel);
        return stage != null ? stage.Name : Name;
    }

    /// <summary>Model path at given star level (evolution model if defined, else base ModelPath).</summary>
    public string GetModelPath(int starLevel)
    {
        var stage = Evolutions?.FirstOrDefault(e => e.StarLevel == starLevel);
        return stage != null ? stage.ModelPath : ModelPath;
    }
}
