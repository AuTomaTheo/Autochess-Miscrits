using AutoChessGame.Networking;

namespace AutoChessGame.Game;

/// <summary>
/// Extension methods for GameManager to sync PvP actions.
/// </summary>
public static class PvPGameManagerExtensions
{
    /// <summary>
    /// Purchase a unit from shop and sync to Supabase if in PvP match.
    /// </summary>
    public static bool PurchaseWithSync(this GameManager gameManager, int slotIndex)
    {
        var shop = gameManager.Shop;
        var progression = gameManager.Progression;
        
        if (slotIndex < 0 || slotIndex >= shop.Slots.Count) return false;
        var slot = shop.Slots[slotIndex];
        if (slot.IsEmpty || progression.Gold < slot.Cost) return false;
        
        var creatureId = slot.Creature?.Id;
        if (creatureId == null) return false;
        
        // Purchase locally
        if (!shop.Purchase(slotIndex, progression))
            return false;

        // Combine 3× same star into next star (shop phase only)
        gameManager.TryCombineUnits();
        
        // Sync to Supabase if in PvP match
        if (gameManager.IsPvPMatch)
        {
            var syncService = gameManager.GetMatchSyncService();
            var matchState = gameManager.GetMatchState();
            
            if (syncService != null && matchState != null)
            {
                _ = syncService.SendAction("purchase", new Dictionary<string, object>
                {
                    ["slot_index"] = slotIndex,
                    ["creature_id"] = creatureId
                }, matchState.CurrentRound);
                
                // Update progression in Supabase
                _ = syncService.UpdatePlayerProgression(progression);
            }
        }
        
        return true;
    }
    
    /// <summary>
    /// Refresh shop and sync to Supabase if in PvP match.
    /// </summary>
    public static void RefreshWithSync(this GameManager gameManager)
    {
        var shop = gameManager.Shop;
        var progression = gameManager.Progression;
        
        if (progression.Gold < ShopSystem.RefreshCost) return;
        
        // Refresh locally (exclude 3★ from shop)
        shop.Refresh(progression, gameManager.GetCreatureIdsAt3Star());
        
        // Sync to Supabase if in PvP match
        if (gameManager.IsPvPMatch)
        {
            var syncService = gameManager.GetMatchSyncService();
            var matchState = gameManager.GetMatchState();
            
            if (syncService != null && matchState != null)
            {
                _ = syncService.SendAction("refresh", new Dictionary<string, object>(), matchState.CurrentRound);
                _ = syncService.UpdatePlayerProgression(progression);
            }
        }
    }
    
    /// <summary>
    /// Buy EXP and sync to Supabase if in PvP match.
    /// </summary>
    public static bool BuyExpWithSync(this GameManager gameManager)
    {
        var progression = gameManager.Progression;
        
        if (!progression.BuyExp())
            return false;
        
        // Sync to Supabase if in PvP match
        if (gameManager.IsPvPMatch)
        {
            var syncService = gameManager.GetMatchSyncService();
            var matchState = gameManager.GetMatchState();
            
            if (syncService != null && matchState != null)
            {
                _ = syncService.SendAction("buy_exp", new Dictionary<string, object>(), matchState.CurrentRound);
                _ = syncService.UpdatePlayerProgression(progression);
            }
        }
        
        return true;
    }
}
