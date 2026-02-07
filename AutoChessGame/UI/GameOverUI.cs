using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Game over screen when player health &lt;= 0.</summary>
public static class GameOverUI
{
    public static void Draw(bool isGameOver, int round)
    {
        if (!isGameOver) return;
        var center = new System.Numerics.Vector2(400, 300);
        ImGui.SetNextWindowPos(center, ImGuiCond.Always, new System.Numerics.Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(320, 120));
        ImGui.Begin("Game Over", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
        ImGui.Text("You have been eliminated.");
        ImGui.Text($"Round reached: {round}");
        ImGui.Spacing();
        ImGui.Text("Return to main menu: close this window and click Play to start a new game.");
        ImGui.End();
    }
}
