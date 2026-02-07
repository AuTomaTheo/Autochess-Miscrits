using AutoChessGame.Game;
using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Board view: placement hints, tile info (optional).</summary>
public static class BoardUI
{
    public static void Draw(GamePhase phase, BoardSystem? board)
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(300, 10));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(220, 0));
        ImGui.Begin("Board", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize);
        ImGui.Text("Board 7×4");
        if (phase == GamePhase.Shop)
            ImGui.TextWrapped("Place units from Shop bench: set Col (0–6), Row (0–3), then click Place.");
        else if (phase == GamePhase.Combat)
            ImGui.Text("Combat in progress.");
        else
            ImGui.Text("Placement phase.");
        ImGui.End();
    }
}
