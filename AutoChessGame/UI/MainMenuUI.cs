using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Main menu: Find Match (PvP only), Settings (placeholder), Quit. No single-player; game is 100% PvP online.</summary>
public static class MainMenuUI
{
    public static bool WantsFindMatch { get; private set; }
    public static bool WantsQuit { get; private set; }

    public static void Reset()
    {
        WantsFindMatch = false;
        WantsQuit = false;
    }

    public static void Draw()
    {
        WantsFindMatch = false;
        WantsQuit = false;
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, 0));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(400, 350));
        ImGui.Begin("Auto Chess", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
        ImGui.Text("Main Menu");
        ImGui.Spacing();
        if (ImGui.Button("Find Match", new System.Numerics.Vector2(200, 40)))
            WantsFindMatch = true;
        ImGui.Spacing();
        if (ImGui.Button("Settings", new System.Numerics.Vector2(200, 40)))
            { /* placeholder */ }
        ImGui.Spacing();
        if (ImGui.Button("Quit", new System.Numerics.Vector2(200, 40)))
            WantsQuit = true;
        ImGui.End();
    }
}
