using OpenTK.Mathematics;

namespace AutoChessGame.Engine;

/// <summary>
/// Isometric-style camera: fixed angle, zoom, and smooth pan.
/// Produces view and projection matrices for the renderer.
/// </summary>
public class Camera
{
    /// <summary>World position the camera looks at (pan target).</summary>
    public Vector3 Target { get; set; }

    /// <summary>Distance from target (zoom). Larger = farther.</summary>
    public float Zoom { get; set; } = 15f;

    /// <summary>Vertical angle in radians (e.g. 0.6f ≈ 34° from horizontal for isometric feel).</summary>
    public float VerticalAngle { get; set; } = 0.6f;

    /// <summary>Horizontal angle in radians (rotation around Y). 0 = from +Z, Pi = from -Z (behind board).</summary>
    public float HorizontalAngle { get; set; } = MathF.PI; // behind board (back view)

    /// <summary>Minimum zoom (closer).</summary>
    public float MinZoom { get; set; } = 5f;

    /// <summary>Maximum zoom (farther).</summary>
    public float MaxZoom { get; set; } = 40f;

    /// <summary>Pan speed in units per second.</summary>
    public float PanSpeed { get; set; } = 10f;

    /// <summary>Zoom speed multiplier.</summary>
    public float ZoomSpeed { get; set; } = 2f;

    /// <summary>Mouse drag pan sensitivity (world units per pixel).</summary>
    public float MousePanSensitivity { get; set; } = 0.02f;

    /// <summary>Current view matrix (world to camera).</summary>
    public Matrix4 ViewMatrix => Matrix4.LookAt(EyePosition, Target, Vector3.UnitY);

    /// <summary>Current eye position in world space.</summary>
    public Vector3 EyePosition
    {
        get
        {
            float x = Zoom * MathF.Cos(VerticalAngle) * MathF.Sin(HorizontalAngle);
            float y = Zoom * MathF.Sin(VerticalAngle);
            float z = Zoom * MathF.Cos(VerticalAngle) * MathF.Cos(HorizontalAngle);
            return Target + new Vector3(x, y, z);
        }
    }

    /// <summary>Projection matrix (camera to clip). Aspect from viewport width/height.</summary>
    public Matrix4 GetProjectionMatrix(float aspectRatio, float near = 0.1f, float far = 500f)
    {
        if (aspectRatio <= 0f) aspectRatio = 16f / 9f; // guard against 0 or negative (e.g. window not sized yet)
        return Matrix4.CreatePerspectiveFieldOfView(MathHelper.DegreesToRadians(50f), aspectRatio, near, far);
    }

    /// <summary>Clamp zoom to [MinZoom, MaxZoom].</summary>
    public void ClampZoom()
    {
        Zoom = Math.Clamp(Zoom, MinZoom, MaxZoom);
    }

    /// <summary>Pan by a delta in world XZ (e.g. from input).</summary>
    public void Pan(float deltaX, float deltaZ)
    {
        var right = Vector3.Normalize(Vector3.Cross(EyePosition - Target, Vector3.UnitY));
        var forward = Vector3.Normalize(new Vector3(-MathF.Sin(HorizontalAngle), 0, -MathF.Cos(HorizontalAngle)));
        Target += right * deltaX + forward * deltaZ;
    }

    /// <summary>Zoom in/out. Positive = zoom out (increase distance).</summary>
    public void ZoomBy(float delta)
    {
        Zoom += delta * ZoomSpeed;
        ClampZoom();
    }

    /// <summary>Get world-space ray from screen position (for picking). Origin and direction.</summary>
    /// <remarks>Screen coordinates use top-left origin (Y=0 at top). Returns ray from camera through screen point.
    /// Uses standard OpenGL unproject method: unproject near and far points, then calculate ray direction.</remarks>
    public (Vector3 origin, Vector3 direction) GetRayFromScreen(float screenX, float screenY, int viewportWidth, int viewportHeight, float aspectRatio)
    {
        // Get current camera matrices (these update dynamically when camera moves)
        float aspect = (float)viewportWidth / Math.Max(1, viewportHeight);
        Matrix4 proj = GetProjectionMatrix(aspect);
        Matrix4 view = ViewMatrix; // Uses current EyePosition and Target
        
        // Convert screen coordinates to NDC (Normalized Device Coordinates)
        // Screen: top-left origin (Y=0 at top), X: 0 to viewportWidth, Y: 0 to viewportHeight
        // NDC: bottom-left origin (Y=-1 at bottom), X: -1 to 1, Y: -1 to 1
        float ndcX = (2.0f * screenX) / viewportWidth - 1.0f;
        float ndcY = 1.0f - (2.0f * screenY) / viewportHeight; // Flip Y: screen top=0 -> NDC top=1
        
        // Unproject two points: one on near plane (z=-1) and one on far plane (z=1) in NDC
        // This gives us two points in world space that define the ray
        Matrix4 invViewProj = Matrix4.Invert(view * proj);
        
        // Near point in NDC (z = -1)
        Vector4 nearNDC = new Vector4(ndcX, ndcY, -1.0f, 1.0f);
        Vector4 nearWorld4 = nearNDC * invViewProj; // Note: OpenTK uses row-vector multiplication
        if (Math.Abs(nearWorld4.W) < 0.0001f) nearWorld4.W = 0.0001f;
        nearWorld4 /= nearWorld4.W;
        Vector3 nearWorld = new Vector3(nearWorld4.X, nearWorld4.Y, nearWorld4.Z);
        
        // Far point in NDC (z = 1)
        Vector4 farNDC = new Vector4(ndcX, ndcY, 1.0f, 1.0f);
        Vector4 farWorld4 = farNDC * invViewProj;
        if (Math.Abs(farWorld4.W) < 0.0001f) farWorld4.W = 0.0001f;
        farWorld4 /= farWorld4.W;
        Vector3 farWorld = new Vector3(farWorld4.X, farWorld4.Y, farWorld4.Z);
        
        // Ray origin is the camera position (EyePosition)
        Vector3 origin = EyePosition;
        
        // Ray direction is from near point to far point, normalized
        Vector3 direction = Vector3.Normalize(farWorld - nearWorld);
        
        // Debug logging
        Engine.DebugLogger.Log($"Ray: screen=({screenX:F1},{screenY:F1}), NDC=({ndcX:F3},{ndcY:F3}), EyePos=({EyePosition.X:F2},{EyePosition.Y:F2},{EyePosition.Z:F2}), near=({nearWorld.X:F2},{nearWorld.Y:F2},{nearWorld.Z:F2}), far=({farWorld.X:F2},{farWorld.Y:F2},{farWorld.Z:F2}), dir=({direction.X:F3},{direction.Y:F3},{direction.Z:F3})");
        
        return (origin, direction);
    }
}
