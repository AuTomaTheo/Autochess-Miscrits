using OpenTK.Mathematics;

namespace AutoChessGame.Engine;

/// <summary>
/// A drawable object in the scene: mesh reference and world transform.
/// </summary>
public class SceneObject
{
    /// <summary>Mesh ID or handle used by the renderer (e.g. "cube", "placeholder", or path).</summary>
    public string MeshId { get; set; } = "placeholder";

    /// <summary>World position.</summary>
    public Vector3 Position { get; set; }

    /// <summary>Scale.</summary>
    public Vector3 Scale { get; set; } = Vector3.One;

    /// <summary>Rotation in radians (e.g. Y-up: Y = yaw).</summary>
    public float RotationY { get; set; }

    /// <summary>Optional tint color (RGB). If null, renderer uses default.</summary>
    public Vector3? Color { get; set; }

    /// <summary>World matrix: Position * Rotation * Scale.</summary>
    public Matrix4 WorldMatrix
    {
        get
        {
            var t = Matrix4.CreateTranslation(Position);
            var r = Matrix4.CreateRotationY(RotationY);
            var s = Matrix4.CreateScale(Scale);
            return s * r * t;
        }
    }
}

/// <summary>
/// Scene representation: list of drawable objects.
/// The renderer draws all objects each frame.
/// Thread-safe: uses lock to prevent collection modification during enumeration.
/// </summary>
public class Scene
{
    private readonly List<SceneObject> _objects = new();
    private readonly object _lock = new object();

    /// <summary>All scene objects. Returns a snapshot to prevent enumeration issues.</summary>
    public IReadOnlyList<SceneObject> Objects
    {
        get
        {
            lock (_lock)
            {
                // Return a copy to prevent "collection was modified" errors
                return _objects.ToList();
            }
        }
    }

    /// <summary>Add an object to the scene.</summary>
    public void Add(SceneObject obj)
    {
        lock (_lock)
        {
            _objects.Add(obj);
        }
    }

    /// <summary>Remove an object from the scene.</summary>
    public bool Remove(SceneObject obj)
    {
        lock (_lock)
        {
            return _objects.Remove(obj);
        }
    }

    /// <summary>Clear all objects.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _objects.Clear();
        }
    }
}
