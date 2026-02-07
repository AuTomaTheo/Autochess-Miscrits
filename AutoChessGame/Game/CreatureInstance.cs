using OpenTK.Mathematics;

namespace AutoChessGame.Game;

/// <summary>Runtime state of a creature in combat: HP, position, target, state.</summary>
public enum CreatureState
{
    Idle,
    Moving,
    Attacking,
    Casting,
    Dead
}

/// <summary>
/// Runtime instance of a creature on the board or in combat.
/// Holds data reference, current HP, position, target, state, cooldowns.
/// </summary>
public class CreatureInstance
{
    /// <summary>Unique instance ID (used by BoardSystem and CombatSystem).</summary>
    public int InstanceId { get; set; }

    /// <summary>Data from creatures.json.</summary>
    public Creature Data { get; set; } = null!;

    /// <summary>0 = player team, 1 = enemy team.</summary>
    public int Team { get; set; }

    public int CurrentHp { get; set; }
    public Vector3 Position { get; set; }
    /// <summary>Board tile when on board; (-1,-1) when in combat movement.</summary>
    public int BoardCol { get; set; } = -1;
    public int BoardRow { get; set; } = -1;

    public CreatureInstance? Target { get; set; }
    public CreatureState State { get; set; } = CreatureState.Idle;

    /// <summary>Seconds until next attack (0 = can attack).</summary>
    public float AttackCooldown { get; set; }
    /// <summary>Seconds until ability can be cast again.</summary>
    public float AbilityCooldown { get; set; }

    /// <summary>Trait modifiers (set by TraitSystem).</summary>
    public int AttackModifierPercent { get; set; }
    public int DefenseModifierFlat { get; set; }
    public int HealthBonusFlat { get; set; }

    public bool IsAlive => State != CreatureState.Dead && CurrentHp > 0;

    /// <summary>Effective attack (base + trait modifiers).</summary>
    public int EffectiveAttack => Math.Max(1, Data.Attack + (int)(Data.Attack * AttackModifierPercent / 100f));
    /// <summary>Effective defense (base + trait modifiers).</summary>
    public int EffectiveDefense => Math.Max(0, Data.Defense + DefenseModifierFlat);
    /// <summary>Effective max HP (base + trait modifiers).</summary>
    public int EffectiveMaxHp => Math.Max(1, Data.Health + HealthBonusFlat);
}
