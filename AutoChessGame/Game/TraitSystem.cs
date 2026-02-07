namespace AutoChessGame.Game;

/// <summary>
/// Scans board (player units), counts traits by key (element/species), applies modifiers from active thresholds.
/// Modifiers applied dynamically when board changes; call ApplyModifiers after placement changes.
/// </summary>
public class TraitSystem
{
    private readonly CreatureSystem _creatures;
    private List<Trait> _traits = new();

    public IReadOnlyList<Trait> Traits => _traits;

    public TraitSystem(CreatureSystem creatures)
    {
        _creatures = creatures;
    }

    public void LoadTraits()
    {
        _traits = GameDataLoader.LoadTraits();
    }

    /// <summary>Apply trait modifiers to all player (team 0) instances. Clear then recalc from board.</summary>
    public void ApplyModifiers()
    {
        foreach (var inst in _creatures.GetAlive(0))
        {
            inst.AttackModifierPercent = 0;
            inst.DefenseModifierFlat = 0;
            inst.HealthBonusFlat = 0;
        }

        var playerOnBoard = _creatures.GetAlive(0).Where(c => c.BoardCol >= 0 && c.BoardRow >= 0).ToList();
        foreach (var trait in _traits)
        {
            int count = playerOnBoard.Count(c => MatchesTrait(c, trait));
            int tier = GetActiveTier(trait, count);
            if (tier < 0) continue;
            var effect = trait.Effects.Length > tier ? trait.Effects[tier] : null;
            if (effect == null) continue;
            foreach (var inst in playerOnBoard)
            {
                inst.AttackModifierPercent += effect.AttackPercent;
                inst.DefenseModifierFlat += effect.DefenseFlat;
                inst.HealthBonusFlat += effect.HealthFlat;
            }
        }
        foreach (var inst in playerOnBoard)
            inst.CurrentHp = inst.EffectiveMaxHp;
    }

    private static bool MatchesTrait(CreatureInstance c, Trait trait)
    {
        if (trait.Key == "element") return string.Equals(c.Data.Element, trait.Value, StringComparison.OrdinalIgnoreCase);
        if (trait.Key == "species") return string.Equals(c.Data.Species, trait.Value, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>Highest active tier index (0-based), or -1 if none.</summary>
    private static int GetActiveTier(Trait trait, int count)
    {
        for (int i = trait.Thresholds.Length - 1; i >= 0; i--)
            if (count >= trait.Thresholds[i])
                return i;
        return -1;
    }

    /// <summary>Get active trait count for player board (for UI).</summary>
    public Dictionary<string, int> GetActiveTraitCounts()
    {
        var playerOnBoard = _creatures.GetAlive(0).Where(c => c.BoardCol >= 0 && c.BoardRow >= 0).ToList();
        var dict = new Dictionary<string, int>();
        foreach (var trait in _traits)
        {
            int count = playerOnBoard.Count(c => MatchesTrait(c, trait));
            if (count > 0)
                dict[trait.Id] = count;
        }
        return dict;
    }
}
