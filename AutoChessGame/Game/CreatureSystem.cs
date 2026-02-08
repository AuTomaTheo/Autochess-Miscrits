using OpenTK.Mathematics;
using AutoChessGame.Engine;

namespace AutoChessGame.Game;

/// <summary>
/// Loads creatures from JSON, spawns instances on board, maps to SceneObjects, handles death (remove from board + scene).
/// </summary>
public class CreatureSystem
{
    private readonly List<Creature> _creatureData = new();
    private readonly List<Ability> _abilityData = new();
    private readonly List<CreatureInstance> _instances = new();
    private readonly Dictionary<int, SceneObject> _instanceToSceneObject = new();
    private int _nextInstanceId;
    private readonly Scene _scene;
    private readonly BoardSystem _board;

    public IReadOnlyList<Creature> CreatureData => _creatureData;
    public IReadOnlyList<Ability> AbilityData => _abilityData;
    public IReadOnlyList<CreatureInstance> Instances => _instances;

    public CreatureSystem(Scene scene, BoardSystem board)
    {
        _scene = scene;
        _board = board;
    }

    /// <summary>Load creatures and abilities from Data/*.json.</summary>
    public void LoadData()
    {
        var (creatures, abilities, _) = GameDataLoader.LoadAll();
        _creatureData.Clear();
        _creatureData.AddRange(creatures);
        RegisterPvECreeps();
        _abilityData.Clear();
        _abilityData.AddRange(abilities);
    }

    /// <summary>PvE-only units: Creep 1/2/3 (150 HP, low atk/def). Not offered in shop.</summary>
    private void RegisterPvECreeps()
    {
        foreach (var (id, name) in new[] { ("creep_1", "Creep 1"), ("creep_2", "Creep 2"), ("creep_3", "Creep 3") })
        {
            _creatureData.Add(new Creature
            {
                Id = id,
                Name = name,
                Element = "Neutral",
                Species = "Creep",
                Rarity = 0,
                StarLevel = 1,
                Health = 150,
                Attack = 8,
                Defense = 5,
                AttackSpeed = 1f,
                AbilityId = "",
                ModelPath = "placeholder",
                AnimationSet = "default"
            });
        }
    }

    /// <summary>Get creature definition by id.</summary>
    public Creature? GetCreatureById(string id)
    {
        return _creatureData.FirstOrDefault(c => c.Id == id);
    }

    /// <summary>Get ability definition by id.</summary>
    public Ability? GetAbilityById(string id)
    {
        return _abilityData.FirstOrDefault(a => a.Id == id);
    }

    /// <summary>Spawn a creature on the board (1★ by default). Use overload with starLevel for player units.</summary>
    public CreatureInstance? SpawnOnBoard(string creatureId, int col, int row, int team) => SpawnOnBoard(creatureId, 1, col, row, team);

    /// <summary>Spawn a creature on the board at the given tile. Star level 1–3 scales stats. Returns the instance or null.</summary>
    /// <remarks>Creates both CreatureInstance (logic) and SceneObject (visual). They MUST always have the same Position.</remarks>
    public CreatureInstance? SpawnOnBoard(string creatureId, int starLevel, int col, int row, int team)
    {
        var data = GetCreatureById(creatureId);
        if (data == null || !_board.IsValidPlacement(col, row, true)) return null;
        if (starLevel < 1) starLevel = 1;
        if (starLevel > 3) starLevel = 3;

        int id = _nextInstanceId++;
        Vector3 worldPos = BoardSystem.GetUnitWorldPosition(col, row);
        var instance = new CreatureInstance
        {
            InstanceId = id,
            Data = data,
            StarLevel = starLevel,
            Team = team,
            Position = worldPos,
            BoardCol = col,
            BoardRow = row,
            State = CreatureState.Idle
        };
        instance.CurrentHp = instance.EffectiveMaxHp;
        _instances.Add(instance);
        _board.PlaceCreature(col, row, id);

        // Create SceneObject with EXACT same position - model is attached to unit (use evolution model if defined)
        var sceneObj = new SceneObject
        {
            MeshId = data.GetModelPath(starLevel),
            Position = worldPos, // MUST match instance.Position exactly
            Scale = new Vector3(1f, 1f, 1f),
            Color = TeamColor(team)
        };
        _scene.Add(sceneObj);
        _instanceToSceneObject[id] = sceneObj;
        
        // Verify positions match (debug check)
        if (Vector3.DistanceSquared(sceneObj.Position, instance.Position) > 0.0001f)
        {
            Engine.DebugLogger.Log($"WARNING: Position mismatch on spawn! instance.Position={instance.Position}, sceneObj.Position={sceneObj.Position}");
        }
        
        return instance;
    }

    /// <summary>Update scene object positions from instance positions (call each frame).</summary>
    /// <remarks>CRITICAL: SceneObject.Position MUST always equal CreatureInstance.Position. The model follows the unit.</remarks>
    /// <param name="selectedInstanceId">Instance ID of selected unit (for highlighting); null = none.</param>
    public void SyncSceneObjects(int? selectedInstanceId = null)
    {
        foreach (var inst in _instances)
        {
            if (!inst.IsAlive) continue;
            if (_instanceToSceneObject.TryGetValue(inst.InstanceId, out var obj))
            {
                // CRITICAL: SceneObject position MUST always match CreatureInstance position exactly
                // The model is attached to the unit - they are one and the same
                obj.Position = inst.Position;
                
                if (inst.Target != null)
                    obj.RotationY = MathF.Atan2(inst.Target.Position.X - inst.Position.X, inst.Target.Position.Z - inst.Position.Z);
                
                // Update color based on selection (highlight selected units)
                bool isSelected = selectedInstanceId.HasValue && selectedInstanceId.Value == inst.InstanceId;
                if (isSelected)
                {
                    // Bright highlight color (cyan-tinted)
                    obj.Color = new Vector3(0.9f, 1f, 1f);
                    DebugLogger.Log($"SyncSceneObjects: Highlighting instanceId={inst.InstanceId} ({inst.Data.GetDisplayName(inst.StarLevel)}) at pos=({inst.Position.X:F2},{inst.Position.Y:F2},{inst.Position.Z:F2}), selectedInstanceId={selectedInstanceId}");
                }
                else
                {
                    // Normal team color
                    obj.Color = TeamColor(inst.Team);
                }
            }
        }
    }

    /// <summary>Mark instance dead and remove from board and scene.</summary>
    public void Kill(CreatureInstance instance)
    {
        instance.State = CreatureState.Dead;
        instance.CurrentHp = 0;
        if (instance.BoardCol >= 0 && instance.BoardRow >= 0)
            _board.RemoveCreature(instance.BoardCol, instance.BoardRow);
        instance.BoardCol = -1;
        instance.BoardRow = -1;
        if (_instanceToSceneObject.Remove(instance.InstanceId, out var obj))
            _scene.Remove(obj);
    }

    /// <summary>Get all alive instances (optionally for one team).</summary>
    public IEnumerable<CreatureInstance> GetAlive(int? team = null)
    {
        foreach (var i in _instances)
            if (i.IsAlive && (team == null || i.Team == team.Value))
                yield return i;
    }

    /// <summary>Get the SceneObject for a creature instance, or null if not found.</summary>
    public SceneObject? GetSceneObject(int instanceId)
    {
        return _instanceToSceneObject.TryGetValue(instanceId, out var obj) ? obj : null;
    }

    /// <summary>Get player (team 0) instance at board tile, or null.</summary>
    public CreatureInstance? GetInstanceAt(int col, int row)
    {
        return _instances.FirstOrDefault(i => i.IsAlive && i.Team == 0 && i.BoardCol == col && i.BoardRow == row);
    }

    /// <summary>Remove unit from board and scene; returns (Creature data, star level) for bench or sell. Only for team 0.</summary>
    public (Creature? Data, int StarLevel) RemoveFromBoardReturnCreature(int instanceId)
    {
        var inst = _instances.FirstOrDefault(i => i.InstanceId == instanceId && i.Team == 0);
        if (inst == null) return (null, 1);
        if (inst.BoardCol >= 0 && inst.BoardRow >= 0)
            _board.RemoveCreature(inst.BoardCol, inst.BoardRow);
        inst.BoardCol = -1;
        inst.BoardRow = -1;
        if (_instanceToSceneObject.Remove(inst.InstanceId, out var obj))
            _scene.Remove(obj);
        var data = inst.Data;
        var starLevel = inst.StarLevel;
        _instances.Remove(inst);
        return (data, starLevel);
    }

    /// <summary>Move a board unit to another tile. If target is empty, move; if occupied (by same team), swap positions.</summary>
    public bool MoveBoardUnit(int instanceId, int toCol, int toRow)
    {
        if (!_board.IsInBounds(toCol, toRow)) return false;
        var inst = _instances.FirstOrDefault(i => i.InstanceId == instanceId && i.Team == 0 && i.BoardCol >= 0);
        if (inst == null) return false;
        int fromCol = inst.BoardCol, fromRow = inst.BoardRow;
        var other = GetInstanceAt(toCol, toRow);
        if (other == null)
        {
            _board.RemoveCreature(fromCol, fromRow);
            _board.PlaceCreature(toCol, toRow, instanceId);
            inst.BoardCol = toCol;
            inst.BoardRow = toRow;
            inst.Position = BoardSystem.GetUnitWorldPosition(toCol, toRow);
            return true;
        }
        _board.RemoveCreature(fromCol, fromRow);
        _board.RemoveCreature(toCol, toRow);
        _board.PlaceCreature(toCol, toRow, instanceId);
        _board.PlaceCreature(fromCol, fromRow, other.InstanceId);
        inst.BoardCol = toCol;
        inst.BoardRow = toRow;
        inst.Position = BoardSystem.GetUnitWorldPosition(toCol, toRow);
        other.BoardCol = fromCol;
        other.BoardRow = fromRow;
        other.Position = BoardSystem.GetUnitWorldPosition(fromCol, fromRow);
        return true;
    }

    private static Vector3 TeamColor(int team)
    {
        return team == 0 ? new Vector3(0.4f, 0.7f, 0.9f) : new Vector3(0.9f, 0.4f, 0.4f);
    }

    /// <summary>Clear all instances and remove from scene/board (e.g. new round).</summary>
    public void ClearAll()
    {
        foreach (var inst in _instances)
        {
            if (inst.BoardCol >= 0 && inst.BoardRow >= 0)
                _board.RemoveCreature(inst.BoardCol, inst.BoardRow);
            if (_instanceToSceneObject.TryGetValue(inst.InstanceId, out var obj))
                _scene.Remove(obj);
        }
        _instances.Clear();
        _instanceToSceneObject.Clear();
    }

    /// <summary>Remove all units of a team from board and scene (e.g. before spawning new enemy round).</summary>
    public void ClearTeam(int team)
    {
        var toRemove = _instances.Where(i => i.Team == team).ToList();
        foreach (var inst in toRemove)
        {
            if (inst.BoardCol >= 0 && inst.BoardRow >= 0)
                _board.RemoveCreature(inst.BoardCol, inst.BoardRow);
            if (_instanceToSceneObject.Remove(inst.InstanceId, out var obj))
                _scene.Remove(obj);
            _instances.Remove(inst);
        }
    }
}
