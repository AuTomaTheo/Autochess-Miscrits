using AutoChessGame.Game;
using ImGuiNET;
using OpenTK.Mathematics;

namespace AutoChessGame.UI;

/// <summary>Renders unit names above 3D models using ImGui.</summary>
public static class UnitNameLabels
{
    /// <summary>Project 3D world position to screen coordinates (for ImGui text rendering).</summary>
    /// <returns>Screen position (x, y) or null if behind camera or outside viewport.</returns>
    public static System.Numerics.Vector2? WorldToScreen(Vector3 worldPos, Matrix4 view, Matrix4 projection, int viewportWidth, int viewportHeight)
    {
        // Transform to clip space: multiply view and projection first, then transform
        var viewProj = view * projection;
        var worldVec4 = new Vector4(worldPos.X, worldPos.Y, worldPos.Z, 1f);
        var clipPos = worldVec4 * viewProj;
        
        // Perspective divide
        if (Math.Abs(clipPos.W) < 0.0001f) return null; // Behind camera
        clipPos /= clipPos.W;
        
        // Check if in view frustum
        if (clipPos.X < -1f || clipPos.X > 1f || clipPos.Y < -1f || clipPos.Y > 1f || clipPos.Z < -1f || clipPos.Z > 1f)
            return null;
        
        // Convert NDC to screen coordinates (ImGui uses top-left origin)
        float screenX = (clipPos.X + 1f) * 0.5f * viewportWidth;
        float screenY = (1f - clipPos.Y) * 0.5f * viewportHeight; // Flip Y for top-left origin
        
        return new System.Numerics.Vector2(screenX, screenY);
    }
    
    /// <summary>Draw name labels above all units on the board.</summary>
    public static void Draw(CreatureSystem creatures, Matrix4 view, Matrix4 projection, int viewportWidth, int viewportHeight)
    {
        foreach (var inst in creatures.GetAlive(null))
        {
            if (!inst.IsAlive) continue;
            
            // Position label slightly above unit (Y offset)
            Vector3 labelPos = inst.Position + new Vector3(0, 1.2f, 0);
            var screenPos = WorldToScreen(labelPos, view, projection, viewportWidth, viewportHeight);
            
            if (screenPos.HasValue)
            {
                string name = inst.Data.GetDisplayName(inst.StarLevel);
                var textSize = ImGui.CalcTextSize(name);
                var pos = screenPos.Value;
                pos.X -= textSize.X * 0.5f; // Center text horizontally
                pos.Y -= textSize.Y; // Position above unit
                
                // Draw text with background for visibility
                var drawList = ImGui.GetBackgroundDrawList();
                var bgColor = System.Numerics.Vector4.Zero with { W = 0.7f }; // Semi-transparent black
                var textColor = System.Numerics.Vector4.One; // White text
                
                // Draw background rectangle
                var bgMin = new System.Numerics.Vector2(pos.X - 2, pos.Y - 2);
                var bgMax = new System.Numerics.Vector2(pos.X + textSize.X + 2, pos.Y + textSize.Y + 2);
                drawList.AddRectFilled(bgMin, bgMax, ImGui.ColorConvertFloat4ToU32(bgColor));
                
                // Draw text
                drawList.AddText(pos, ImGui.ColorConvertFloat4ToU32(textColor), name);
            }
        }
    }
    
    /// <summary>Draw name labels above bench units on the stand.</summary>
    public static void DrawBench(ShopSystem shop, Matrix4 view, Matrix4 projection, int viewportWidth, int viewportHeight, float standZ, float standSlotSpacing)
    {
        const int benchSize = ShopSystem.MaxBenchSize;
        float startX = -(benchSize - 1) * 0.5f * standSlotSpacing;
        
        for (int i = 0; i < benchSize; i++)
        {
            var slot = shop.GetBenchSlot(i);
            if (slot == null) continue;
            float x = startX + i * standSlotSpacing;
            Vector3 labelPos = new Vector3(x, 1.5f, standZ);
            var screenPos = WorldToScreen(labelPos, view, projection, viewportWidth, viewportHeight);
            
            if (screenPos.HasValue)
            {
                string name = $"{slot.Name} {slot.StarLevel}★";
                var textSize = ImGui.CalcTextSize(name);
                var pos = screenPos.Value;
                pos.X -= textSize.X * 0.5f; // Center text horizontally
                pos.Y -= textSize.Y; // Position above unit
                
                // Draw text with background for visibility
                var drawList = ImGui.GetBackgroundDrawList();
                var bgColor = System.Numerics.Vector4.Zero with { W = 0.7f }; // Semi-transparent black
                var textColor = System.Numerics.Vector4.One; // White text
                
                // Draw background rectangle
                var bgMin = new System.Numerics.Vector2(pos.X - 2, pos.Y - 2);
                var bgMax = new System.Numerics.Vector2(pos.X + textSize.X + 2, pos.Y + textSize.Y + 2);
                drawList.AddRectFilled(bgMin, bgMax, ImGui.ColorConvertFloat4ToU32(bgColor));
                
                // Draw text
                drawList.AddText(pos, ImGui.ColorConvertFloat4ToU32(textColor), name);
            }
        }
    }
}
