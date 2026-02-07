using AutoChessGame.Game;
using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Debug: phase (FPS count removed).</summary>
public static class DebugUI
{
    public static bool Show { get; set; } = true;

    public static void Draw(GameManager? gameManager)
    {
        if (!Show) return;
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 320));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(200, 0));
        ImGui.Begin("Debug", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize);
        if (gameManager != null)
            ImGui.Text($"Phase: {gameManager.Phase}");
        ImGui.End();
    }
}
