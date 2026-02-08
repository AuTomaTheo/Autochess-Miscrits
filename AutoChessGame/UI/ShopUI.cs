using System.Runtime.InteropServices;
using System.Text;
using AutoChessGame.Game;
using ImGuiNET;

namespace AutoChessGame.UI;

/// <summary>Shop panel: slots, purchase, refresh, gold, bench (drag to board), Start Combat.</summary>
public static class ShopUI
{
    public const string BenchPayloadType = "BENCH_CREATURE";
    /// <summary>Screen rect of the sell zone (min, max) for 3D board drag-drop. Set each frame when drawn.</summary>
    public static (System.Numerics.Vector2 Min, System.Numerics.Vector2 Max)? SellZoneScreenRect { get; private set; }

    public static void Draw(ShopSystem shop, ProgressionState progression, GameManager? gameManager)
    {
        bool canPlaceAndSell = gameManager != null && gameManager.Phase == GamePhase.Shop;
        const float shopHeight = 260f;
        float displayH = ImGui.GetIO().DisplaySize.Y;
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, displayH - shopHeight - 10), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(520, shopHeight));
        ImGui.Begin("Shop", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
        if (!canPlaceAndSell)
            ImGui.TextColored(new System.Numerics.Vector4(1f, 0.85f, 0.4f, 1f), "Combat — buy/refresh only. Place/remove/sell in shop phase.");
        ImGui.Text($"Gold: {progression.Gold}");
        ImGui.SameLine();
        if (ImGui.Button("Refresh (1g)"))
        {
            if (gameManager != null && gameManager.IsPvPMatch)
            {
                // Use PvP sync version
                gameManager.RefreshWithSync();
            }
            else
            {
                // PvE - no sync needed; exclude 3★ from shop
                shop.Refresh(progression, gameManager?.GetCreatureIdsAt3Star());
            }
        }
        // Hide "Start Combat" button for PvP matches (combat auto-starts when timer expires)
        if (gameManager == null || !gameManager.IsPvPMatch)
        {
            ImGui.SameLine();
            if (gameManager != null && ImGui.Button("Start Combat"))
                gameManager.StartCombatFromShop();
        }
        ImGui.Separator();
        ImGui.Text("Slots:");
        for (int i = 0; i < shop.Slots.Count; i++)
        {
            var slot = shop.Slots[i];
            if (i > 0) ImGui.SameLine();
            ImGui.BeginGroup();
            if (slot.IsEmpty)
                ImGui.Text("(empty)");
            else
            {
                ImGui.Text(slot.Creature!.GetDisplayName(1));
                ImGui.Text($"{slot.Cost}g");
                bool canPurchase = progression.Gold >= slot.Cost && shop.BenchUnitCount < ShopSystem.MaxBenchSize;
                if (!canPurchase && shop.BenchUnitCount >= ShopSystem.MaxBenchSize)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, new System.Numerics.Vector4(0.5f, 0.5f, 0.5f, 1f)); // Gray out button
                    ImGui.Button($"Bench Full##{i}");
                    ImGui.PopStyleColor();
                }
                else if (ImGui.Button($"Buy##{i}") && canPurchase)
                {
                    if (gameManager != null && gameManager.IsPvPMatch)
                    {
                        // Use PvP sync version
                        gameManager.PurchaseWithSync(i);
                    }
                    else
                    {
                        shop.Purchase(i, progression);
                        gameManager?.TryCombineUnits();
                    }
                }
            }
            ImGui.EndGroup();
        }
        ImGui.Separator();
        ImGui.Text($"Bench ({shop.BenchUnitCount}/{ShopSystem.MaxBenchSize}): { (canPlaceAndSell ? "drag to board to place (or swap). Drag to sell zone or use Sell in Creature Info." : "place/remove/sell only in shop phase.") }");
        if (shop.BenchUnitCount >= ShopSystem.MaxBenchSize)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.5f, 0f, 1f));
            ImGui.Text("⚠ Bench is full! Sell or place units to make room.");
            ImGui.PopStyleColor();
        }
        for (int i = 0; i < ShopSystem.MaxBenchSize; i++)
        {
            var slot = shop.GetBenchSlot(i);
            if (slot == null) continue;
            string label = $"{slot.Name} {slot.StarLevel}★";
            ImGui.PushID($"bench_{i}_{slot.CreatureId}");
            if (ImGui.Button(label, new System.Numerics.Vector2(120, 0)))
            { }
            if (canPlaceAndSell && ImGui.BeginDragDropSource(ImGuiDragDropFlags.SourceAllowNullID))
            {
                var bytes = Encoding.UTF8.GetBytes(i.ToString());
                var h = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try { ImGui.SetDragDropPayload(BenchPayloadType, h.AddrOfPinnedObject(), (uint)bytes.Length); }
                finally { h.Free(); }
                ImGui.Text($"Drop on board →");
                ImGui.EndDragDropSource();
            }
            ImGui.PopID();
            ImGui.SameLine();
        }
        if (shop.BenchUnitCount == 0)
            ImGui.Text("(bench empty — buy from slots above)");
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new System.Numerics.Vector4(0.4f, 0.2f, 0.2f, 0.6f));
        ImGui.BeginChild("SellZone", new System.Numerics.Vector2(140, 32));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6);
        ImGui.Text(canPlaceAndSell ? " Drop here to sell " : " (shop phase only) ");
        if (canPlaceAndSell && ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload(BenchPayloadType);
            int size = payload.DataSize;
            if (size > 0 && size < 256 && gameManager != null)
            {
                var buf = new byte[size];
                Marshal.Copy(payload.Data, buf, 0, size);
                string indexStr = Encoding.UTF8.GetString(buf);
                if (int.TryParse(indexStr, out int idx) && idx >= 0 && idx < ShopSystem.MaxBenchSize && shop.GetBenchSlot(idx) != null)
                    gameManager.SellFromBench(idx);
            }
            ImGui.EndDragDropTarget();
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
        SellZoneScreenRect = canPlaceAndSell ? (ImGui.GetItemRectMin(), ImGui.GetItemRectMax()) : null;
        ImGui.End();
    }
}
