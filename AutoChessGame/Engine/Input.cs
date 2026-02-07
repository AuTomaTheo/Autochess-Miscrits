using OpenTK.Mathematics;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace AutoChessGame.Engine;

/// <summary>
/// Wraps keyboard and mouse state for the current frame.
/// Poll from the GameWindow's KeyboardState and MouseState each frame.
/// </summary>
public class Input
{
    /// <summary>Keyboard state for this frame.</summary>
    public KeyboardState Keyboard { get; private set; } = null!; // Set in Update() before use

    /// <summary>Mouse state for this frame.</summary>
    public MouseState Mouse { get; private set; } = null!; // Set in Update() before use

    /// <summary>Update state from the window. Call once per frame before game logic.</summary>
    public void Update(KeyboardState keyboard, MouseState mouse)
    {
        Keyboard = keyboard;
        Mouse = mouse;
    }

    /// <summary>True if the key is currently held.</summary>
    public bool IsKeyDown(Keys key) => Keyboard.IsKeyDown(key);

    /// <summary>True if the key was just pressed this frame (optional; requires previous state to be stored for proper "just pressed").</summary>
    public bool IsKeyPressed(Keys key) => Keyboard.IsKeyPressed(key);

    /// <summary>True if the mouse button is currently held.</summary>
    public bool IsMouseButtonDown(MouseButton button) => Mouse.IsButtonDown(button);

    /// <summary>Mouse position in window coordinates.</summary>
    public Vector2 MousePosition => Mouse.Position;

    /// <summary>Mouse scroll delta (vertical).</summary>
    public float ScrollDelta => Mouse.ScrollDelta.Y;
}
