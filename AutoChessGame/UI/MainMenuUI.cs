using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Main menu: Play (PvE), Find Match (PvP), Settings (placeholder), Quit.</summary>
public static class MainMenuUI
{
    public static bool WantsPlay { get; private set; }
    public static bool WantsFindMatch { get; private set; }
    public static bool WantsQuit { get; private set; }

    public static void Reset()
    {
        WantsPlay = false;
        WantsFindMatch = false;
        WantsQuit = false;
    }

    public static void Draw()
    {
        WantsPlay = false;
        WantsFindMatch = false;
        WantsQuit = false;
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(0, 0));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(400, 350));
        ImGui.Begin("Auto Chess", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
        ImGui.Text("Main Menu");
        ImGui.Spacing();
        if (ImGui.Button("Play (PvE)", new System.Numerics.Vector2(200, 40)))
            WantsPlay = true;
        ImGui.Spacing();
        if (ImGui.Button("Find Match (PvP)", new System.Numerics.Vector2(200, 40)))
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
