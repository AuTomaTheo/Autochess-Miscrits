using AutoChessGame.Game;
using AutoChessGame.Engine;
using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Creature info panel: selected creature stats (board unit or bench unit).</summary>
public static class CreatureInfoUI
{
    /// <summary>Instance ID of selected creature on board; null = none.</summary>
    public static int? SelectedInstanceId { get; set; }

    /// <summary>Creature ID of selected unit on stand (bench); null = none.</summary>
    public static string? SelectedBenchCreatureId { get; set; }
    
    /// <summary>Bench index of selected unit (for highlighting); null = none.</summary>
    public static int? SelectedBenchIndex { get; set; }

    public static void Draw(CreatureSystem creatures, TraitSystem? traits, GameManager? gameManager = null)
    {
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 400));
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(260, 0));
        ImGui.Begin("Creature Info", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize);

        CreatureInstance? inst = null;
        Creature? benchCreature = null;

        if (SelectedInstanceId.HasValue)
        {
            // Try to find the instance - check both alive and all instances
            inst = creatures.Instances.FirstOrDefault(i => i.InstanceId == SelectedInstanceId.Value && i.IsAlive);
            
            // CRITICAL: Never clear SelectedInstanceId here - it's managed by Window.cs picking logic
            // Only Window.cs should modify SelectedInstanceId to prevent race conditions and selection jumping
            // If unit is not found, just don't display info, but keep the selection intact
            // This prevents selection from being cleared between mouse press and release
            if (inst == null)
            {
                // Unit not found or not alive - but DON'T clear selection here
                // Window.cs will handle clearing when appropriate (e.g., unit dies, round ends)
                // Log for debugging but don't modify SelectedInstanceId
                DebugLogger.Log($"CreatureInfoUI: SelectedInstanceId={SelectedInstanceId.Value} not found or not alive, but keeping selection");
            }
        }
        if (inst == null && !string.IsNullOrEmpty(SelectedBenchCreatureId))
            benchCreature = creatures.GetCreatureById(SelectedBenchCreatureId);
        // Don't auto-select first unit if nothing is selected - let user explicitly click
        // This prevents selection from jumping to a different unit
        // if (inst == null && benchCreature == null)
        //     inst = creatures.GetAlive(0).FirstOrDefault();

        if (inst != null)
        {
            var d = inst.Data;
            ImGui.Text(inst.Data.GetDisplayName(inst.StarLevel) + " (on board)");
            ImGui.Separator();
            ImGui.Text($"HP: {inst.CurrentHp} / {inst.EffectiveMaxHp}");
            ImGui.Text($"Attack: {inst.EffectiveAttack}");
            ImGui.Text($"Defense: {inst.EffectiveDefense}");
            ImGui.Text($"Element: {d.Element}  Species: {d.Species}");
            if (inst.AttackModifierPercent != 0 || inst.DefenseModifierFlat != 0 || inst.HealthBonusFlat != 0)
            {
                ImGui.Spacing();
                ImGui.Text("Trait bonuses:");
                if (inst.AttackModifierPercent != 0) ImGui.Text($"  Attack: +{inst.AttackModifierPercent}%");
                if (inst.DefenseModifierFlat != 0) ImGui.Text($"  Defense: +{inst.DefenseModifierFlat}");
                if (inst.HealthBonusFlat != 0) ImGui.Text($"  Health: +{inst.HealthBonusFlat}");
            }
            if (gameManager != null && inst.BoardCol >= 0 && gameManager.Phase == GamePhase.Shop)
            {
                int refund = ShopSystem.SellRefund(inst.Data, inst.StarLevel);
                if (ImGui.Button($"Sell (+{refund}g)"))
                {
                    gameManager.SellFromBoard(inst.InstanceId);
                    SelectedInstanceId = null;
                }
            }
        }
        else if (benchCreature != null)
        {
            int benchStar = 1;
            if (gameManager != null && SelectedBenchIndex.HasValue)
            {
                var s = gameManager.Shop.GetBenchSlot(SelectedBenchIndex.Value);
                if (s != null) benchStar = s.StarLevel;
            }
            float starMult = benchStar switch { 1 => 1f, 2 => 1.8f, 3 => 2.5f, _ => 1f };
            int effHp = (int)(benchCreature.Health * starMult);
            int effAtk = (int)(benchCreature.Attack * starMult);
            int effDef = (int)(benchCreature.Defense * starMult);
            ImGui.Text($"{benchCreature.GetDisplayName(benchStar)} {benchStar}★ (on stand)");
            ImGui.Separator();
            ImGui.Text($"HP: {effHp}  Attack: {effAtk}  Defense: {effDef}");
            ImGui.Text($"Element: {benchCreature.Element}  Species: {benchCreature.Species}");
            ImGui.Spacing();
            ImGui.TextWrapped(gameManager?.Phase == GamePhase.Shop ? "Drag this unit onto the board to place it." : "Place/remove/sell only in shop phase.");
            if (gameManager != null && gameManager.Phase == GamePhase.Shop && SelectedBenchIndex.HasValue)
            {
                int refund = ShopSystem.SellRefund(benchCreature, benchStar);
                if (ImGui.Button($"Sell (+{refund}g)"))
                {
                    gameManager.SellFromBench(SelectedBenchIndex.Value);
                    SelectedBenchIndex = null;
                    SelectedBenchCreatureId = null;
                }
            }
        }
        else
            ImGui.Text("(click a unit on the board or stand)");

        ImGui.End();
    }
}
