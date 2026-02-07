using ImGuiNET;
using AutoChessGame.Networking;
using AutoChessGame.Engine;

namespace AutoChessGame.UI;

/// <summary>
/// UI for displaying the 8-player lobby: player list, HP bars, match status, shop timer.
/// </summary>
public static class LobbyUI
{
    private static MatchState? _matchState;
    private static DateTime? _cachedShopPhaseEndTime;
    private static DateTime _timerStartTime = DateTime.MinValue;
    private static int _initialTimerSeconds = 30;
    private static int _lastRound = -1; // Track round to detect new rounds
    private static DateTime? _lastUpdateTime;
    private static bool _shopPhaseExpiredConsumed = false; // So we only trigger combat once
    private const float UpdateInterval = 1.0f; // Update every second

    /// <summary>Returns true once when the local shop timer has just hit 0. Call from main thread to trigger combat.</summary>
    public static bool TryConsumeShopPhaseExpired()
    {
        if (!_shopPhaseExpiredConsumed && _timerStartTime != DateTime.MinValue && _initialTimerSeconds > 0)
        {
            var elapsed = DateTime.UtcNow - _timerStartTime;
            var secondsRemaining = Math.Max(0, _initialTimerSeconds - (int)Math.Floor(elapsed.TotalSeconds));
            if (secondsRemaining <= 0)
            {
                _shopPhaseExpiredConsumed = true;
                return true;
            }
        }
        return false;
    }

    public static void SetMatchState(MatchState? matchState)
    {
        _matchState = matchState;
        _lastUpdateTime = DateTime.Now;
        
        if (matchState == null)
        {
            _cachedShopPhaseEndTime = null;
            _timerStartTime = DateTime.MinValue;
            _lastRound = -1;
            return;
        }
        
        // Check if this is a new round - if so, reset the timer
        bool isNewRound = _lastRound != matchState.CurrentRound && _lastRound != -1;
        if (isNewRound)
        {
            DebugLogger.Log($"New round detected: {_lastRound} -> {matchState.CurrentRound}, resetting timer");
            _lastRound = matchState.CurrentRound;
            _cachedShopPhaseEndTime = null; // Reset cache for new round
            _timerStartTime = DateTime.MinValue;
            _initialTimerSeconds = 30;
            _shopPhaseExpiredConsumed = false; // Allow combat trigger again next round
        }
        else if (_lastRound == -1)
        {
            // First time seeing a round
            _lastRound = matchState.CurrentRound;
        }
        
        // Initialize timer ONLY if:
        // 1. Timer is not already initialized (timerStartTime is MinValue), AND
        // 2. We have a valid timer from database, AND
        // 3. Match is in progress
        if (_timerStartTime == DateTime.MinValue && 
            matchState.ShopPhaseEndTime.HasValue && 
            matchState.Status == "in_progress")
        {
            var newTimer = matchState.ShopPhaseEndTime.Value;
            
            // Calculate initial seconds remaining
            var timeLeft = newTimer - DateTime.UtcNow;
            var secondsLeft = (int)Math.Max(0, Math.Floor(timeLeft.TotalSeconds));
            
            // Only set if reasonable (between 1 and 60 seconds)
            if (secondsLeft >= 1 && secondsLeft <= 60)
            {
                _cachedShopPhaseEndTime = newTimer;
                _timerStartTime = DateTime.UtcNow;
                _initialTimerSeconds = secondsLeft;
                DebugLogger.Log($"Timer initialized: {_initialTimerSeconds}s remaining, Round {matchState.CurrentRound}, Start time: {_timerStartTime:HH:mm:ss}");
            }
            else
            {
                DebugLogger.Log($"Timer value out of range: {secondsLeft}s, ignoring");
            }
        }
        // DO NOT update timer if it's already initialized (prevents oscillation)
        else if (matchState.Status != "in_progress")
        {
            // Match not in progress - clear timer
            _cachedShopPhaseEndTime = null;
            _timerStartTime = DateTime.MinValue;
            _lastRound = -1;
        }
    }

    private const int PanelWidth = 280;
    private const int BattleLogHeight = 88;
    private const int HeaderHeight = 52;

    public static void Draw(float deltaTime)
    {
        if (_matchState == null) return;

        if (_lastUpdateTime == null || (DateTime.Now - _lastUpdateTime.Value).TotalSeconds >= UpdateInterval)
            _lastUpdateTime = DateTime.Now;

        var viewport = ImGui.GetMainViewport();
        float viewH = viewport.Size.Y;
        float viewW = viewport.Size.X;
        float x = viewW - PanelWidth;
        ImGui.SetNextWindowPos(new System.Numerics.Vector2(x, 0), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(PanelWidth, viewH), ImGuiCond.Always);

        if (ImGui.Begin("Players", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar))
        {
            float remainingH = viewH - HeaderHeight - BattleLogHeight - 24f;
            float rowH = remainingH / 8f;
            if (rowH < 24f) rowH = 24f;

            // --- Header: Round + Timer (compact) ---
            ImGui.Text($"Round {_matchState.CurrentRound}");
            if (_matchState.Status == "in_progress")
            {
                if (_timerStartTime != DateTime.MinValue && _initialTimerSeconds > 0)
                {
                    var elapsed = DateTime.UtcNow - _timerStartTime;
                    var secondsRemaining = Math.Max(0, _initialTimerSeconds - (int)Math.Floor(elapsed.TotalSeconds));
                    if (secondsRemaining > 0 && secondsRemaining <= 60)
                    {
                        ImGui.SameLine(PanelWidth - 80);
                        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1, 1, 0, 1));
                        ImGui.Text($"{secondsRemaining}s");
                        ImGui.PopStyleColor();
                        var progress = Math.Max(0, Math.Min(1, (float)secondsRemaining / 30f));
                        ImGui.ProgressBar(progress, new System.Numerics.Vector2(-1, 6), "");
                    }
                    else if (secondsRemaining <= 0)
                    {
                        ImGui.SameLine(PanelWidth - 120);
                        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1, 0.3f, 0.3f, 1));
                        ImGui.Text("Combat!");
                        ImGui.PopStyleColor();
                    }
                }
            }
            ImGui.Separator();

            // --- Battle log (compact, scrollable) ---
            if (ImGui.BeginChild("BattleLog", new System.Numerics.Vector2(-1, BattleLogHeight)))
            {
                var logEntries = BattleLog.GetEntries();
                if (logEntries.Count == 0)
                    ImGui.TextDisabled("(no battles yet)");
                else
                {
                    foreach (var e in logEntries)
                        ImGui.TextUnformatted($"{e.Message}");
                    ImGui.SetScrollHereY(1f);
                }
            }
            ImGui.EndChild();
            ImGui.Separator();

            // --- 8 players: TFT-style rows, no scroll, all visible ---
            foreach (var player in _matchState.Players.OrderBy(p => p.Position))
            {
                DrawTftPlayerRow(player, _matchState.CurrentPlayerId == player.Id, rowH);
            }

            // Winner
            if (_matchState.Status == "finished" && _matchState.WinnerId != null)
            {
                ImGui.Separator();
                var winner = _matchState.Players.FirstOrDefault(p => p.UserId == _matchState.WinnerId);
                if (winner != null)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1, 1, 0, 1));
                    ImGui.Text($"Winner: {(winner.IsBot ? winner.BotName : "You")}");
                    ImGui.PopStyleColor();
                }
            }
        }
        ImGui.End();
    }

    /// <summary>TFT-style row: HP number | HP bar | Name | W/L streak. No avatar. Optional border for streak.</summary>
    private static void DrawTftPlayerRow(MatchPlayer player, bool isCurrentPlayer, float rowHeight)
    {
        var name = player.IsBot ? (player.BotName ?? $"Bot {player.Position}") : "You";
        if (name.Length > 12) name = name.Substring(0, 11) + "…";
        bool hasWinStreak = player.WinStreak > 0;
        bool hasLossStreak = player.LossStreak > 0;
        string streakStr = hasWinStreak ? $"W{player.WinStreak}" : hasLossStreak ? $"L{player.LossStreak}" : "";

        int hp = Math.Max(-99, Math.Min(100, player.Hp));
        float hpPercent = Math.Max(0, Math.Min(1, hp / 100f));
        var hpColor = hpPercent > 0.5f ? new System.Numerics.Vector4(0.2f, 0.8f, 0.2f, 1f)
            : hpPercent > 0.25f ? new System.Numerics.Vector4(0.9f, 0.7f, 0.1f, 1f)
            : new System.Numerics.Vector4(0.85f, 0.2f, 0.2f, 1f);
        if (player.IsEliminated) hpColor = new System.Numerics.Vector4(0.4f, 0.4f, 0.4f, 1f);

        // Row border: yellow = win streak, red = loss streak (TFT-like)
        if (hasWinStreak)
            ImGui.PushStyleColor(ImGuiCol.Border, new System.Numerics.Vector4(1, 0.85f, 0.2f, 1));
        else if (hasLossStreak)
            ImGui.PushStyleColor(ImGuiCol.Border, new System.Numerics.Vector4(0.9f, 0.25f, 0.2f, 1));
        if (isCurrentPlayer)
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new System.Numerics.Vector4(0.2f, 0.45f, 0.8f, 0.35f));

        ImGui.BeginChild($"##row_{player.Id}", new System.Numerics.Vector2(-1, rowHeight));
        if (hasWinStreak || hasLossStreak) ImGui.PopStyleColor();
        if (isCurrentPlayer) ImGui.PopStyleColor();

        float barW = ImGui.GetContentRegionAvail().X - 42f - 60f - 24f; // HP num, name, streak
        if (barW < 20) barW = 20;

        // HP number (left)
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (rowHeight - ImGui.GetTextLineHeight()) * 0.5f);
        ImGui.Text($"{hp}");
        ImGui.SameLine(28);

        // HP bar
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - (rowHeight - ImGui.GetTextLineHeight()) * 0.5f);
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, hpColor);
        ImGui.ProgressBar(hpPercent, new System.Numerics.Vector2(barW, rowHeight - 6), "");
        ImGui.PopStyleColor();
        ImGui.SameLine(28 + barW + 4);

        // Name (and optional ELIM)
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (rowHeight - ImGui.GetTextLineHeight()) * 0.5f);
        if (player.IsEliminated)
            ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.6f, 0.6f, 0.6f, 1));
        ImGui.TextUnformatted(name);
        if (player.IsEliminated) ImGui.PopStyleColor();
        if (player.IsEliminated) { ImGui.SameLine(); ImGui.TextColored(new System.Numerics.Vector4(1, 0.3f, 0.3f, 1), "ELIM"); }

        // Streak (right)
        if (!string.IsNullOrEmpty(streakStr))
        {
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - 22);
            if (hasWinStreak)
                ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1, 0.9f, 0.3f, 1));
            else
                ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1, 0.4f, 0.3f, 1));
            ImGui.Text(streakStr);
            ImGui.PopStyleColor();
        }

        ImGui.EndChild();
    }
}
