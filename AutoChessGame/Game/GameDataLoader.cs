using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoChessGame.Game;

/// <summary>
/// Loads creatures and abilities from Data/*.json using System.Text.Json.
/// JSON files are copied to output (bin) so paths are relative to AppContext.BaseDirectory.
/// </summary>
public static class GameDataLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Load all creature definitions from Data/creatures.json.</summary>
    /// <param name="dataDir">Base directory for Data folder (default: AppContext.BaseDirectory).</param>
    /// <returns>List of creatures; empty if file missing or invalid.</returns>
    public static List<Creature> LoadCreatures(string? dataDir = null)
    {
        dataDir ??= AppContext.BaseDirectory;
        string path = Path.Combine(dataDir, "Data", "creatures.json");
        if (!File.Exists(path))
            return new List<Creature>();

        try
        {
            string json = File.ReadAllText(path);
            var list = JsonSerializer.Deserialize<List<Creature>>(json, JsonOptions);
            return list ?? new List<Creature>();
        }
        catch (JsonException)
        {
            return new List<Creature>();
        }
    }

    /// <summary>Load all ability definitions from Data/abilities.json.</summary>
    /// <param name="dataDir">Base directory for Data folder (default: AppContext.BaseDirectory).</param>
    /// <returns>List of abilities; empty if file missing or invalid.</returns>
    public static List<Ability> LoadAbilities(string? dataDir = null)
    {
        dataDir ??= AppContext.BaseDirectory;
        string path = Path.Combine(dataDir, "Data", "abilities.json");
        if (!File.Exists(path))
            return new List<Ability>();

        try
        {
            string json = File.ReadAllText(path);
            var list = JsonSerializer.Deserialize<List<Ability>>(json, JsonOptions);
            return list ?? new List<Ability>();
        }
        catch (JsonException)
        {
            return new List<Ability>();
        }
    }

    /// <summary>Load all trait definitions from Data/traits.json.</summary>
    public static List<Trait> LoadTraits(string? dataDir = null)
    {
        dataDir ??= AppContext.BaseDirectory;
        string path = Path.Combine(dataDir, "Data", "traits.json");
        if (!File.Exists(path))
            return new List<Trait>();

        try
        {
            string json = File.ReadAllText(path);
            var list = JsonSerializer.Deserialize<List<Trait>>(json, JsonOptions);
            return list ?? new List<Trait>();
        }
        catch (JsonException)
        {
            return new List<Trait>();
        }
    }

    /// <summary>Load creatures, abilities, and traits.</summary>
    public static (List<Creature> Creatures, List<Ability> Abilities, List<Trait> Traits) LoadAll(string? dataDir = null)
    {
        return (LoadCreatures(dataDir), LoadAbilities(dataDir), LoadTraits(dataDir));
    }
}
