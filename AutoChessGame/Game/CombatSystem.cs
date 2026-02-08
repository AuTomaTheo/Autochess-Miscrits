using OpenTK.Mathematics;

namespace AutoChessGame.Game;

/// <summary>
/// Automatic combat: acquire target, move toward target, attack when in range, cast ability, death handling, win condition.
/// Deterministic, no physics; distance-based only. Call Tick(dt) each fixed step.
/// </summary>
public class CombatSystem
{
    /// <summary>Distance at which unit can melee attack.</summary>
    public float AttackRange { get; set; } = 1.5f;
    /// <summary>Movement speed in units per second.</summary>
    public float MoveSpeed { get; set; } = 4f;
    /// <summary>Ability cooldown when cast (seconds).</summary>
    public float AbilityCooldownDuration { get; set; } = 8f;

    private readonly CreatureSystem _creatures;
    private bool _combatEnded;
    private int? _winnerTeam; // 0 = player, 1 = enemy, null = ongoing

    public bool CombatEnded => _combatEnded;
    public int? WinnerTeam => _winnerTeam;

    public CombatSystem(CreatureSystem creatures)
    {
        _creatures = creatures;
    }

    /// <summary>Run one fixed step of combat. Call from GameManager each fixed tick.</summary>
    public void Tick(float fixedDt)
    {
        if (_combatEnded) return;

        var alive = _creatures.GetAlive().ToList();
        var team0 = alive.Where(c => c.Team == 0).ToList();
        var team1 = alive.Where(c => c.Team == 1).ToList();
        if (team0.Count == 0 || team1.Count == 0)
        {
            _combatEnded = true;
            _winnerTeam = team0.Count > 0 ? 0 : 1;
            return;
        }

        var toKill = new List<CreatureInstance>();
        foreach (var unit in alive)
        {
            if (!unit.IsAlive) continue;
            unit.AttackCooldown = Math.Max(0, unit.AttackCooldown - fixedDt);
            unit.AbilityCooldown = Math.Max(0, unit.AbilityCooldown - fixedDt);

            var enemies = unit.Team == 0 ? team1 : team0;
            CreatureInstance? nearest = null;
            float nearestDist = float.MaxValue;
            foreach (var e in enemies)
            {
                if (!e.IsAlive) continue;
                float d = Vector3.Distance(unit.Position, e.Position);
                if (d < nearestDist) { nearestDist = d; nearest = e; }
            }
            unit.Target = nearest;
            if (nearest == null) continue;

            float dist = Vector3.Distance(unit.Position, nearest.Position);
            bool inRange = dist <= AttackRange;

            var ability = _creatures.GetAbilityById(unit.Data.AbilityId);
            if (ability != null && unit.AbilityCooldown <= 0 && inRange)
            {
                ApplyAbility(unit, nearest, ability, enemies);
                unit.AbilityCooldown = AbilityCooldownDuration;
                unit.State = CreatureState.Casting;
            }
            else if (inRange)
            {
                unit.State = CreatureState.Attacking;
                float attacksPerSecond = unit.Data.AttackSpeed;
                if (attacksPerSecond > 0 && unit.AttackCooldown <= 0)
                {
                    ApplyAttack(unit, nearest);
                    unit.AttackCooldown = 1f / attacksPerSecond;
                }
            }
            else
            {
                unit.State = CreatureState.Moving;
                var dir = Vector3.Normalize(nearest.Position - unit.Position);
                unit.Position += dir * MoveSpeed * fixedDt;
            }
        }

        foreach (var unit in alive)
            if (unit.CurrentHp <= 0)
                toKill.Add(unit);
        foreach (var unit in toKill)
            _creatures.Kill(unit);

        // Re-check win
        team0 = _creatures.GetAlive(0).ToList();
        team1 = _creatures.GetAlive(1).ToList();
        if (team0.Count == 0 || team1.Count == 0)
        {
            _combatEnded = true;
            _winnerTeam = team0.Count > 0 ? 0 : 1;
        }
    }

    private void ApplyAttack(CreatureInstance attacker, CreatureInstance target)
    {
        int damage = ComputeDamage(attacker.EffectiveAttack, target.EffectiveDefense);
        damage = Math.Max(1, (int)(damage * attacker.DamageMultiplier));
        target.CurrentHp = Math.Max(0, target.CurrentHp - damage);
    }

    /// <summary>Damage formula: at least 1; reduced by defense.</summary>
    private static int ComputeDamage(int attack, int defense)
    {
        int raw = Math.Max(1, attack - defense / 2);
        return Math.Max(1, raw);
    }

    private void ApplyAbility(CreatureInstance caster, CreatureInstance primaryTarget, Ability ability, List<CreatureInstance> enemies)
    {
        if (ability.Type == AbilityType.Damage || ability.Type == AbilityType.AOE)
        {
            int damage = Math.Max(1, (int)(ability.Value * caster.DamageMultiplier));
            if (ability.Radius > 0)
            {
                foreach (var e in enemies)
                {
                    if (!e.IsAlive) continue;
                    float d = Vector3.Distance(primaryTarget.Position, e.Position);
                    if (d <= ability.Radius)
                        e.CurrentHp = Math.Max(0, e.CurrentHp - damage);
                }
            }
            else
                primaryTarget.CurrentHp = Math.Max(0, primaryTarget.CurrentHp - damage);
        }
        // Buff/Debuff: skip for Phase 2 (no duration tracking); could apply stat modifier later
    }

    /// <summary>Call when starting a new combat round.</summary>
    public void StartCombat()
    {
        _combatEnded = false;
        _winnerTeam = null;
    }
}
