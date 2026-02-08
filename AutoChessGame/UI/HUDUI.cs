using AutoChessGame.Game;
using AutoChessGame.Networking;
using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Match HUD: gold, level, health, round, phase, opponent (PvP), active traits.</summary>
public static class HUDUI
{
    public static void Draw(ProgressionState progression, GamePhase phase, TraitSystem? traits, GameManager? gameManager = null, MatchState? matchState = null)
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 0));
        ImGui.Begin("HUD", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize);
        if (matchState != null)
        {
            var opp = matchState.GetCurrentOpponent();
            if (opp != null)
            {
                var oppName = opp.IsBot ? (opp.BotName ?? $"Bot {opp.Position}") : "Opponent";
                ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.3f, 1f, 0.5f, 1f));
                ImGui.Text($"Fighting: {oppName}");
                ImGui.PopStyleColor();
                ImGui.Separator();
            }
        }
        ImGui.Text($"Gold: {progression.Gold} (Interest: +{progression.InterestGoldBonus()})");
        ImGui.Text($"Level: {progression.PlayerLevel} (Max Units: {progression.MaxUnitsOnBoard})");
        if (progression.PlayerLevel < 10)
        {
            ImGui.Text($"EXP: {progression.Exp}/{progression.ExpToNextLevel()}");
            if (ImGui.Button($"Buy EXP (4g)##levelup") && progression.Gold >= 4)
            {
                if (gameManager != null && gameManager.IsPvPMatch)
                {
                    // Use PvP sync version
                    gameManager.BuyExpWithSync();
                }
                else
                {
                    // PvE - no sync needed
                    progression.BuyExp();
                }
            }
        }
        else
        {
            ImGui.Text("EXP: MAX LEVEL");
        }
        ImGui.Text($"Health: {progression.Health}");
        ImGui.Text($"Round: {progression.Round}  |  Stage {progression.Stage} (R{progression.RoundInStage}) {(progression.IsPvERound ? "PvE" : "PvP")}");
        ImGui.Text($"Phase: {phase}");
        if (progression.WinStreak > 0)
            ImGui.Text($"Win Streak: {progression.WinStreak} (+{progression.StreakGoldBonus()}g)");
        if (progression.LossStreak > 0)
            ImGui.Text($"Loss Streak: {progression.LossStreak} (+{progression.StreakGoldBonus()}g)");
        if (traits != null)
        {
            var counts = traits.GetActiveTraitCounts();
            if (counts.Count > 0)
            {
                ImGui.Spacing();
                ImGui.Text("Traits: " + string.Join(", ", traits.Traits
                    .Where(t => counts.TryGetValue(t.Id, out var n) && n > 0)
                    .Select(t => $"{t.Name} ({counts[t.Id]})")));
            }
        }
        ImGui.End();
    }
}
