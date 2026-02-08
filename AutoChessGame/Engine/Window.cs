using System.Runtime.InteropServices;
using System.Text;
using AutoChessGame.Game;
using AutoChessGame.UI;
using AutoChessGame.Networking;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using System.Linq;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace AutoChessGame.Engine;

/// <summary>
/// Main game window: OpenTK GameWindow with game loop (input → update → render).
/// Uses fixed timestep for simulation and variable framerate for rendering.
/// </summary>
public class GameWindow : OpenTK.Windowing.Desktop.GameWindow
{
    private readonly Time _time = new();
    private readonly Input _input = new();
    private readonly Camera _camera = new();
    private readonly Scene _scene = new();
    private readonly Renderer _renderer = new();
    private Vector2? _lastMousePosForPan;
    private bool _leftMouseWasDown;
    /// <summary>When dragging from 3D stand cube: creature Id to place on release.</summary>
    private string? _dragFromStandCreatureId;
    /// <summary>When dragging from board: instance Id to move/swap or send to bench on release.</summary>
    private int? _dragFromBoardInstanceId;
    private Vector2 _dragStartMouse;
    private int? _lastSelectedBoardUnitId; // Track last selected board unit to detect if selection changes on release
    private int? _lastSelectedBenchIndex; // Track last selected bench index to prevent selection jumping on release
    private GameManager? _gameManager;
    private ImGuiController? _imGui;
    
    // PvP Matchmaking
    private AutoChessGame.Networking.MatchmakingService? _matchmakingService;
    private AutoChessGame.Networking.MatchSyncService? _matchSyncService;
    private AutoChessGame.Game.BotManager? _botManager;
    private AutoChessGame.Networking.MatchState? _currentMatchState;
    private string? _currentMatchId;
    private string? _currentPlayerId;
    private string? _currentUserId; // Temporary: use GUID for testing
    private bool _isInPvPMatch = false;
    private bool _isFindingMatch = false; // Loading state
    private string? _matchmakingError = null;
    private DateTime _lastMatchStateUpdate = DateTime.MinValue;
    private bool _pendingGameInitialization = false;
    /// <summary>Set when save-bots async completes; consume on main thread to start combat.</summary>
    private volatile bool _startCombatThisFrame = false;
    /// <summary>Pairings just created for this round (passed to bot manager so it doesn't rely on refetch).</summary>
    private List<MatchPairing>? _pairingsForCombat = null;
    /// <summary>Skip periodic match state refresh until combat has started (so pairings aren't overwritten before bot combats).</summary>
    private bool _skipNextMatchStateRefresh = false;
    private GamePhase _lastGamePhase = GamePhase.Placement;
    private const float MatchStateUpdateInterval = 1.0f; // Update match state every second
    /// <summary>Pairing keys "round:id1:id2" (id1&lt;id2) completed this combat phase; when count reaches 4 we advance to shop.</summary>
    private HashSet<string> _completedPairingsThisRound = new();
    /// <summary>Player IDs that have finished PvE combat this round; when count equals total players we advance to shop.</summary>
    private HashSet<string> _completedPvEThisRound = new();
    private int _combatRoundWeAreWaitingFor = -1;

    public Time Time => _time;
    public Input Input => _input;
    public Camera Camera => _camera;
    public Scene Scene => _scene;
    public Renderer Renderer => _renderer;

    public GameWindow()
        : base(
            GameWindowSettings.Default,
            new NativeWindowSettings
            {
                ClientSize = new Vector2i(1280, 720),
                Title = "Auto Chess",
                Flags = ContextFlags.ForwardCompatible,
                API = ContextAPI.OpenGL,
                APIVersion = new Version(3, 3),
                AutoLoadBindings = true
            })
    { }

    protected override void OnLoad()
    {
        base.OnLoad();
        WindowState = OpenTK.Windowing.Common.WindowState.Maximized; // fullscreen windowed (not borderless)
        DebugLogger.Initialize();
        _renderer.Initialize();
        _gameManager = new GameManager(_scene);
        _imGui = new ImGuiController();
        _imGui.Create();
        
        // Initialize PvP services
        _matchmakingService = new AutoChessGame.Networking.MatchmakingService();
        _matchSyncService = new AutoChessGame.Networking.MatchSyncService();
        _botManager = new AutoChessGame.Game.BotManager(_scene);
        _botManager.SetSyncService(_matchSyncService);
        _currentUserId = Guid.NewGuid().ToString(); // Temporary: use GUID for testing (no auth yet)
        // Center camera on board: board is 7x4 tiles
        // X: columns 0-6, center at col 3 = X=0 (centered)
        // Z: rows 0-3, center at row 1.5 = Z=3.0 (middle of board)
        // Y: board is at Y=0, camera looks down at angle
        // Set camera target to board center - this is the point the camera looks at
        // Camera position will be calculated from Target + Zoom + angles
        if (_camera.Target == Vector3.Zero) // Only set if not already initialized (preserve user's camera position)
        {
            _camera.Target = new Vector3(0, 0, 3f); // Center of board (middle row)
            _camera.Zoom = 15f; // Default zoom
        }
    }

    protected override void OnUnload()
    {
        base.OnUnload();
        DebugLogger.Close();
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        GL.Viewport(0, 0, e.Width, e.Height);
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        _time.Update(args.Time);
        _input.Update(KeyboardState, MouseState);

        // Handle pending game initialization (from async matchmaking)
        if (_pendingGameInitialization && _gameManager != null && _currentMatchState != null)
        {
            _pendingGameInitialization = false;
            
            // One shared pool for entire lobby (30 copies per creature total)
            var sharedPool = new SharedPool();
            _gameManager.StartGame(sharedPool);

            if (_matchSyncService != null)
            {
                _gameManager.SetPvPMatch(_matchSyncService, _currentMatchState);
                _botManager?.SetMatchState(_currentMatchState);
                DebugLogger.Log("GameManager configured for PvP match sync");
            }

            if (_botManager != null)
            {
                foreach (var bot in _botManager.Bots)
                    bot.InitializeGame(sharedPool);
                DebugLogger.Log($"Initialized {_botManager.Bots.Count} bots on main thread (shared pool)");
            }
        }
        
        if (_gameManager?.IsInGame == true)
        {
            // Deferred combat start (after bot states saved) - run on main thread
            if (_startCombatThisFrame)
            {
                _startCombatThisFrame = false;
                _skipNextMatchStateRefresh = false;
                var pairingsToUse = _pairingsForCombat;
                _pairingsForCombat = null;
                if (_currentMatchState != null)
                {
                    _completedPairingsThisRound.Clear();
                    _completedPvEThisRound.Clear();
                    _combatRoundWeAreWaitingFor = _currentMatchState.CurrentRound;
                }
                RegisterPairingCompletedCallbacks();
                DebugLogger.Log($"Starting combat (after bot state save); pairings for bots: {(pairingsToUse?.Count ?? 0)}");
                _gameManager.StartCombatFromShop();
                if (_botManager != null && _currentMatchState != null)
                    _ = _botManager.StartCombatForAllBotsAsync(_currentMatchState.CurrentRound, pairingsToUse);
            }
            else if (_isInPvPMatch && _gameManager.Phase == GamePhase.Shop && LobbyUI.TryConsumeShopPhaseExpired())
            {
                DebugLogger.Log("Shop phase timer expired (local), saving bot states then starting combat...");
                _skipNextMatchStateRefresh = true; // don't overwrite state until we've set pairings and started combat
                _ = SaveBotsThenSignalCombatAsync();
            }
            CheckAllCombatsDoneAndAdvance();
            // Apply bot combats when async has loaded opponent boards (bots fight paired opponents)
            _botManager?.ApplyPendingBotCombats();
            
            while (_time.TryConsumeFixedStep())
            {
                float fixedDt = (float)_time.FixedDeltaTime;
                _gameManager.FixedUpdate(fixedDt);
                
                // Update bots if in PvP match
                if (_isInPvPMatch && _botManager != null && _currentMatchState != null)
                {
                    _botManager.Update(fixedDt, _currentMatchState.CurrentRound);
                }
            }
            _gameManager.Update((float)_time.DeltaTime);
            
            // Update match state periodically, or when returning to shop: advance round + 30s timer, then refresh
            if (_isInPvPMatch && _matchmakingService != null && _currentMatchId != null && _currentPlayerId != null)
            {
                bool justReturnedToShop = _lastGamePhase == GamePhase.Combat && _gameManager.Phase == GamePhase.Shop;
                bool intervalElapsed = (DateTime.Now - _lastMatchStateUpdate).TotalSeconds >= MatchStateUpdateInterval;
                if (justReturnedToShop)
                {
                    _ = AdvanceRoundAndRefreshMatchStateAsync();
                    _lastMatchStateUpdate = DateTime.Now;
                }
                else if (intervalElapsed && !_skipNextMatchStateRefresh)
                {
                    _ = UpdateMatchState();
                    _lastMatchStateUpdate = DateTime.Now;
                    if (_gameManager != null && _currentMatchState != null && _matchSyncService != null)
                    {
                        _gameManager.SetPvPMatch(_matchSyncService, _currentMatchState);
                        _botManager?.SetMatchState(_currentMatchState);
                        if (_currentMatchState.Status == "in_progress" && !_currentMatchState.ShopPhaseEndTime.HasValue)
                            DebugLogger.Log("WARNING: Match is in_progress but has no shop phase timer!");
                    }
                }
            }
            if (_gameManager != null)
                _lastGamePhase = _gameManager.Phase;
            // 3D pick/drag runs in Update (before ImGui) so it's not blocked by UI; use raw mouse.
            // Use same viewport calculation as rendering to ensure picking matches display
            if (_gameManager != null && (_gameManager.Phase == GamePhase.Shop || _gameManager.Phase == GamePhase.Combat))
            {
                float mx = _input.MousePosition.X;
                float my = _input.MousePosition.Y;
                int vpW = Size.X;
                int vpH = Math.Max(1, Size.Y);
                float aspect = (float)vpW / vpH;
                UpdateStandAndBoardPicking(mx, my, vpW, vpH, aspect);
            }
        }
        else
        {
            // Main menu: no fixed update; Play/Quit handled in OnRenderFrame after Draw
        }

        // Variable update: camera from input (keyboard + mouse drag).
        float panSpeed = _camera.PanSpeed * (float)_time.DeltaTime;
        if (_input.IsKeyDown(Keys.A)) _camera.Pan(-panSpeed, 0);
        if (_input.IsKeyDown(Keys.D)) _camera.Pan(panSpeed, 0);
        if (_input.IsKeyDown(Keys.W)) _camera.Pan(0, panSpeed);
        if (_input.IsKeyDown(Keys.S)) _camera.Pan(0, -panSpeed);

        // Right-mouse drag to pan camera.
        bool rightDown = _input.IsMouseButtonDown(MouseButton.Right);
        Vector2 mousePos = _input.MousePosition;
        if (rightDown)
        {
            if (_lastMousePosForPan.HasValue)
            {
                Vector2 delta = mousePos - _lastMousePosForPan.Value;
                float sens = _camera.MousePanSensitivity;
                _camera.Pan(-delta.X * sens, delta.Y * sens);
            }
            _lastMousePosForPan = mousePos;
        }
        else
        {
            _lastMousePosForPan = null;
        }

        float zoomDelta = _input.ScrollDelta * 2f;
        if (zoomDelta != 0) _camera.ZoomBy(-zoomDelta);
        if (_input.IsKeyDown(Keys.Escape)) Close();
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        _renderer.Clear();
        // Use consistent aspect ratio calculation for both rendering and picking (guard against 0 size, e.g. fullscreen before first resize)
        int vpW = Math.Max(1, Size.X);
        int vpH = Math.Max(1, Size.Y);
        float aspect = (float)vpW / vpH;
        Matrix4 view = _camera.ViewMatrix;
        Matrix4 proj = _camera.GetProjectionMatrix(aspect);
        _renderer.DrawScene(_scene, view, proj);

        int w = Size.X; int h = Size.Y;
        float mx = _input.MousePosition.X; float my = _input.MousePosition.Y;
        bool m0 = _input.IsMouseButtonDown(MouseButton.Left);
        bool m1 = _input.IsMouseButtonDown(MouseButton.Right);
        int fbW = w; int fbH = h;
        try
        {
            int[] viewport = new int[4];
            GL.GetInteger(GetPName.Viewport, viewport);
            if (viewport[2] > 0 && viewport[3] > 0) { fbW = viewport[2]; fbH = viewport[3]; }
        }
        catch { /* use w,h if GL query fails */ }
        _imGui?.Update(w, h, (float)args.Time, mx, my, m0, m1, fbW, fbH);

        if (_gameManager?.IsInGame == true)
        {
            // Draw drop target first so it's behind; Shop and other panels drawn after receive clicks in overlap (e.g. Buy buttons).
            if (_gameManager.Phase == GamePhase.Shop)
                DrawBoardDropTarget(aspect, w, h);
            HUDUI.Draw(_gameManager.Progression, _gameManager.Phase, _gameManager.Traits, _gameManager, _isInPvPMatch ? _currentMatchState : null);
            BoardUI.Draw(_gameManager.Phase, _gameManager.Board);
            ShopUI.Draw(_gameManager.Shop, _gameManager.Progression, _gameManager);
            CreatureInfoUI.Draw(_gameManager.Creatures, _gameManager.Traits, _gameManager);
            DebugUI.Draw(_gameManager);
            
            UnitNameLabels.Draw(_gameManager.Creatures, view, proj, vpW, vpH);
            if (_gameManager.Phase == GamePhase.Shop || _gameManager.Phase == GamePhase.Combat)
                UnitNameLabels.DrawBench(_gameManager.Shop, view, proj, vpW, vpH, GameManager.StandZ, GameManager.StandSlotSpacing);
        }
        else
        {
            if (_gameManager?.IsGameOver == true)
                GameOverUI.Draw(true, _gameManager.Progression.Round);
            MainMenuUI.Draw();
            
            // Show matchmaking status
            if (_isFindingMatch)
            {
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(400, 100), ImGuiCond.FirstUseEver);
                ImGui.Begin("Finding Match...", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
                ImGui.Text("Searching for match...");
                ImGui.Text("Please wait...");
                ImGui.End();
            }
            
            if (_matchmakingError != null)
            {
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(400, 100), ImGuiCond.FirstUseEver);
                ImGui.Begin("Matchmaking Error", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse);
                ImGui.TextColored(new System.Numerics.Vector4(1, 0, 0, 1), $"Error: {_matchmakingError}");
                if (ImGui.Button("Close"))
                {
                    _matchmakingError = null;
                }
                ImGui.End();
            }
            
            if (MainMenuUI.WantsFindMatch && !_isFindingMatch && !_isInPvPMatch)
            {
                _isFindingMatch = true;
                _matchmakingError = null;
                DebugLogger.Log("Find Match button clicked, starting async matchmaking...");
                Task.Run(async () =>
                {
                    try
                    {
                        await StartPvPMatchAsync();
                    }
                    catch (Exception ex)
                    {
                        DebugLogger.Log($"CRITICAL ERROR in matchmaking: {ex}");
                        _matchmakingError = ex.Message;
                        _isFindingMatch = false;
                    }
                });
            }
            if (MainMenuUI.WantsQuit)
                Close();
        }
        
        // Draw PvP lobby UI if in match
        if (_isInPvPMatch && _currentMatchState != null)
        {
            LobbyUI.Draw((float)_time.DeltaTime);
        }

        _imGui?.Render();
        SwapBuffers();
    }

    /// <summary>Drop target over board region (right side). Also handles click-to-select unit.</summary>
    private const int BoardDropMarginLeft = 400;

    private void DrawBoardDropTarget(float aspect, int w, int h)
    {
        int dropW = Math.Max(0, w - BoardDropMarginLeft);
        ImGuiNET.ImGui.SetNextWindowPos(new System.Numerics.Vector2(BoardDropMarginLeft, 0));
        ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(dropW, h));
        ImGuiNET.ImGui.Begin("BoardDropTarget",
            ImGuiNET.ImGuiWindowFlags.NoTitleBar | ImGuiNET.ImGuiWindowFlags.NoResize | ImGuiNET.ImGuiWindowFlags.NoScrollbar
            | ImGuiNET.ImGuiWindowFlags.NoBackground);

        if (ImGuiNET.ImGui.BeginDragDropTarget())
        {
            var payload = ImGuiNET.ImGui.AcceptDragDropPayload(ShopUI.BenchPayloadType);
            int size = payload.DataSize;
            if (size > 0 && size < 256)
            {
                var buf = new byte[size];
                Marshal.Copy(payload.Data, buf, 0, size);
                string indexStr = Encoding.UTF8.GetString(buf);
                var mp = ImGuiNET.ImGui.GetMousePos();
                var (col, row) = GetTileAtScreenPosition(mp.X, mp.Y, w, h, aspect);
                if (col >= 0 && row >= 0 && _gameManager != null
                    && _gameManager.Board.IsValidPlacement(col, row, false)
                    && int.TryParse(indexStr, out int benchIndex)
                    && benchIndex >= 0 && benchIndex < ShopSystem.MaxBenchSize
                    && _gameManager.Shop.GetBenchSlot(benchIndex) != null)
                    _gameManager.PlaceFromBench(benchIndex, col, row);
            }
            ImGuiNET.ImGui.EndDragDropTarget();
        }
        ImGuiNET.ImGui.End();
    }

    private (int col, int row) GetTileAtScreenPosition(float screenX, float screenY, int vpW, int vpH, float aspect)
    {
        // Use current camera state with same aspect ratio as rendering
        var (origin, direction) = _camera.GetRayFromScreen(screenX, screenY, vpW, vpH, aspect);
        if (Math.Abs(direction.Y) < 0.0001f) return (-1, -1);
        float t = -origin.Y / direction.Y;
        if (t < 0) return (-1, -1);
        var hit = origin + t * direction;
        var (col, row) = BoardSystem.WorldPositionToTile(hit.X, hit.Z);
        DebugLogger.Log($"GetTileAtScreenPosition: screen=({screenX:F1}, {screenY:F1}) -> world hit=({hit.X:F2}, {hit.Y:F2}, {hit.Z:F2}) -> tile=({col}, {row})");
        return (col, row);
    }

    /// <summary>True if mouse is over the stand (bench) region in world (drop board unit onto bench).</summary>
    private bool IsMouseOverStandRegion(float screenX, float screenY, int vpW, int vpH, float aspect)
    {
        return GetBenchTileIndexAtScreen(screenX, screenY, vpW, vpH, aspect).HasValue;
    }

    /// <summary>Bench tile index (0..9) under the given screen position, or null if not over bench.</summary>
    private int? GetBenchTileIndexAtScreen(float screenX, float screenY, int vpW, int vpH, float aspect)
    {
        if (_gameManager == null) return null;
        var (origin, direction) = _camera.GetRayFromScreen(screenX, screenY, vpW, vpH, aspect);
        if (Math.Abs(direction.Y) < 0.0001f) return null;
        float t = -origin.Y / direction.Y;
        if (t < 0) return null;
        var hit = origin + t * direction;
        return _gameManager.GetBenchTileIndexFromWorldPosition(hit.X, hit.Z);
    }

    /// <summary>True if mouse is over the sell zone (drop board unit to sell).</summary>
    private static bool IsMouseOverSellZone(float screenX, float screenY)
    {
        var rect = ShopUI.SellZoneScreenRect;
        if (!rect.HasValue) return false;
        var (min, max) = rect.Value;
        return screenX >= min.X && screenX <= max.X && screenY >= min.Y && screenY <= max.Y;
    }

    /// <summary>Pick/drag from 3D stand cube or click board unit. Shop: stand + board + drag. Combat: board only (click to select/deselect).</summary>
    private void UpdateStandAndBoardPicking(float mouseX, float mouseY, int vpW, int vpH, float aspect)
    {
        if (_gameManager == null) return;
        bool isShop = _gameManager.Phase == GamePhase.Shop;
        bool isCombat = _gameManager.Phase == GamePhase.Combat;
        if (!isShop && !isCombat) return;
        if (mouseX < 200)
        {
            DebugLogger.Log($"Picking skipped: mouseX={mouseX:F1} < 200 (in UI area)");
            return;
        }

        bool leftDown = _input.IsMouseButtonDown(MouseButton.Left);
        bool justPressed = leftDown && !_leftMouseWasDown;
        bool justReleased = !leftDown && _leftMouseWasDown;
        
        bool wasPressedLastFrame = _leftMouseWasDown;
        _leftMouseWasDown = leftDown;
        
        bool actuallyJustPressed = leftDown && !wasPressedLastFrame;
        bool actuallyJustReleased = !leftDown && wasPressedLastFrame;

        if (actuallyJustPressed)
        {
            DebugLogger.Log($"=== MOUSE CLICK === mouse=({mouseX:F1}, {mouseY:F1}), vp=({vpW}x{vpH}), aspect={aspect:F3}");
            // Shop only: check stand (bench) first
            var standHit = isShop ? GetStandCreatureAtScreen(mouseX, mouseY, vpW, vpH, aspect) : null;
            if (standHit.HasValue)
            {
                DebugLogger.Log($"STAND HIT: creatureId={standHit.Value.creatureId}, index={standHit.Value.index}");
                _dragFromStandCreatureId = standHit.Value.creatureId;
                _dragFromBoardInstanceId = null;
                _dragStartMouse = new Vector2(mouseX, mouseY);
                CreatureInfoUI.SelectedBenchCreatureId = standHit.Value.creatureId; // Show info immediately
                CreatureInfoUI.SelectedBenchIndex = standHit.Value.index; // Highlight specific cube by index
                CreatureInfoUI.SelectedInstanceId = null;
                
                // Store the selected bench index to verify it doesn't change on release
                _lastSelectedBenchIndex = standHit.Value.index;
                
                DebugLogger.Log($"  Setting SelectedBenchIndex = {standHit.Value.index}, SelectedBenchCreatureId = {standHit.Value.creatureId}");
                DebugLogger.Log($"  Storing _lastSelectedBenchIndex = {_lastSelectedBenchIndex}");
                
                // Force scene update to show highlight
                _gameManager.Update(0f);
                
                DebugLogger.Log($"  After Update: SelectedBenchIndex = {CreatureInfoUI.SelectedBenchIndex}, SelectedBenchCreatureId = {CreatureInfoUI.SelectedBenchCreatureId}");
                
                return; // Stand hit takes priority - don't check board
            }
            // Only check board if no stand cube was hit
            DebugLogger.Log("No stand hit, checking board units...");
            int? boardId = GetCreatureAtScreenPosition(mouseX, mouseY, vpW, vpH, aspect);
            DebugLogger.Log($"GetCreatureAtScreenPosition returned: boardId={boardId}");
            if (boardId.HasValue)
            {
                // Get unit info for logging
                var selectedUnit = _gameManager.Creatures.Instances.FirstOrDefault(i => i.InstanceId == boardId.Value);
                string unitInfo = selectedUnit != null 
                    ? $"{selectedUnit.Data.GetDisplayName(selectedUnit.StarLevel)} at ({selectedUnit.Position.X:F2},{selectedUnit.Position.Y:F2},{selectedUnit.Position.Z:F2})"
                    : $"instanceId={boardId.Value}";
                
                DebugLogger.Log($"BOARD UNIT HIT ON PRESS: {unitInfo}");
                DebugLogger.Log($"  Setting SelectedInstanceId = {boardId.Value}");
                DebugLogger.Log($"  Current SelectedInstanceId before = {CreatureInfoUI.SelectedInstanceId}");
                
                CreatureInfoUI.SelectedInstanceId = boardId.Value;
                CreatureInfoUI.SelectedBenchCreatureId = null;
                CreatureInfoUI.SelectedBenchIndex = null;
                _dragFromStandCreatureId = null;
                _dragFromBoardInstanceId = isShop ? boardId.Value : null;
                _lastSelectedBoardUnitId = boardId.Value;
                
                DebugLogger.Log($"  SelectedInstanceId after = {CreatureInfoUI.SelectedInstanceId}");
                DebugLogger.Log($"  _lastSelectedBoardUnitId = {_lastSelectedBoardUnitId}");
                
                // Force scene update to show highlight
                _gameManager.Update(0f);
            }
            else
            {
                DebugLogger.Log("No hit (neither stand nor board)");
                // Clicked on empty space - clear all selections and clear "last selected" so release does not restore
                CreatureInfoUI.SelectedBenchCreatureId = null;
                CreatureInfoUI.SelectedBenchIndex = null;
                CreatureInfoUI.SelectedInstanceId = null;
                _dragFromStandCreatureId = null;
                _dragFromBoardInstanceId = null;
                _lastSelectedBoardUnitId = null;
                _lastSelectedBenchIndex = null;
            }
        }
        else if (actuallyJustReleased)
        {
            // On mouse release, only handle drag-and-drop from bench
            // DO NOT re-pick board units or bench units on release - selection was already set on press
            // This prevents selection from jumping to a different unit when mouse is released
            DebugLogger.Log($"=== MOUSE RELEASE === _lastSelectedBoardUnitId={_lastSelectedBoardUnitId}, _lastSelectedBenchIndex={_lastSelectedBenchIndex}, SelectedInstanceId={CreatureInfoUI.SelectedInstanceId}, SelectedBenchIndex={CreatureInfoUI.SelectedBenchIndex}");
            
            // CRITICAL: Restore bench selection if it changed on release (same safeguard as board units)
            if (_lastSelectedBenchIndex.HasValue)
            {
                if (CreatureInfoUI.SelectedBenchIndex != _lastSelectedBenchIndex)
                {
                    DebugLogger.Log($"WARNING: Bench selection changed on release!");
                    DebugLogger.Log($"  Expected: index={_lastSelectedBenchIndex}, Current: index={CreatureInfoUI.SelectedBenchIndex}");
                    DebugLogger.Log($"  Restoring bench selection to index {_lastSelectedBenchIndex}...");
                    
                    // Restore the bench selection that was set on press
                    CreatureInfoUI.SelectedBenchIndex = _lastSelectedBenchIndex;
                    // Also restore the creature ID for the correct index
                    var slot = _gameManager.Shop.GetBenchSlot(_lastSelectedBenchIndex.Value);
                    if (slot != null)
                    {
                        CreatureInfoUI.SelectedBenchCreatureId = slot.CreatureId;
                    }
                    _gameManager.Update(0f);
                    
                    DebugLogger.Log($"  After restore: SelectedBenchIndex = {CreatureInfoUI.SelectedBenchIndex}, SelectedBenchCreatureId = {CreatureInfoUI.SelectedBenchCreatureId}");
                }
                else
                {
                    DebugLogger.Log($"Bench selection unchanged on release (correct)");
                }
            }
            
            if (_lastSelectedBoardUnitId.HasValue)
            {
                if (CreatureInfoUI.SelectedInstanceId != _lastSelectedBoardUnitId)
                {
                    var currentUnit = CreatureInfoUI.SelectedInstanceId.HasValue 
                        ? _gameManager.Creatures.Instances.FirstOrDefault(i => i.InstanceId == CreatureInfoUI.SelectedInstanceId.Value)
                        : null;
                    var expectedUnit = _gameManager.Creatures.Instances.FirstOrDefault(i => i.InstanceId == _lastSelectedBoardUnitId.Value);
                    
                    string currentInfo = currentUnit != null 
                        ? $"{currentUnit.Data.GetDisplayName(currentUnit.StarLevel)} at ({currentUnit.Position.X:F2},{currentUnit.Position.Y:F2},{currentUnit.Position.Z:F2})"
                        : "null";
                    string expectedInfo = expectedUnit != null 
                        ? $"{expectedUnit.Data.GetDisplayName(expectedUnit.StarLevel)} at ({expectedUnit.Position.X:F2},{expectedUnit.Position.Y:F2},{expectedUnit.Position.Z:F2})"
                        : "null";
                    
                    DebugLogger.Log($"WARNING: Selection changed on release!");
                    DebugLogger.Log($"  Expected: {expectedInfo} (instanceId={_lastSelectedBoardUnitId})");
                    DebugLogger.Log($"  Current:  {currentInfo} (instanceId={CreatureInfoUI.SelectedInstanceId})");
                    DebugLogger.Log($"  Restoring selection to {_lastSelectedBoardUnitId}...");
                    
                    // Restore the selection that was set on press
                    CreatureInfoUI.SelectedInstanceId = _lastSelectedBoardUnitId;
                    _gameManager.Update(0f);
                    
                    DebugLogger.Log($"  SelectedInstanceId after restore = {CreatureInfoUI.SelectedInstanceId}");
                }
                else
                {
                    DebugLogger.Log($"Selection unchanged on release (correct)");
                }
            }
            
            if (_dragFromStandCreatureId != null)
            {
                float dist = (new Vector2(mouseX, mouseY) - _dragStartMouse).Length;
                var (col, row) = GetTileAtScreenPosition(mouseX, mouseY, vpW, vpH, aspect);
                DebugLogger.Log($"=== MOUSE RELEASE === dragDist={dist:F1}, tile=({col}, {row}), creatureId={_dragFromStandCreatureId}");
                if (dist > 5f && col >= 0 && row >= 0 && _gameManager.Board.IsValidPlacement(col, row, true) && _lastSelectedBenchIndex.HasValue)
                {
                    int benchIndex = _lastSelectedBenchIndex.Value;
                    if (benchIndex >= 0 && benchIndex < ShopSystem.MaxBenchSize && _gameManager.Shop.GetBenchSlot(benchIndex) != null)
                    {
                        DebugLogger.Log($"PLACING: bench[{benchIndex}] at ({col}, {row})");
                        _gameManager.PlaceFromBench(benchIndex, col, row);
                    }
                }
                else
                {
                    DebugLogger.Log($"DRAG CANCELLED or INVALID: dist={dist:F1}, validTile={col >= 0 && row >= 0}, validPlacement={col >= 0 && row >= 0 && _gameManager.Board.IsValidPlacement(col, row, false)}");
                    // CRITICAL: Restore selection using the stored bench index, NOT by searching for creature ID
                    // Searching by creature ID would find the wrong unit if there are duplicates!
                    if (_lastSelectedBenchIndex.HasValue)
                    {
                        DebugLogger.Log($"  Restoring bench selection to stored index {_lastSelectedBenchIndex}");
                        CreatureInfoUI.SelectedBenchIndex = _lastSelectedBenchIndex;
                        var slot = _gameManager.Shop.GetBenchSlot(_lastSelectedBenchIndex.Value);
                        if (slot != null)
                        {
                            CreatureInfoUI.SelectedBenchCreatureId = slot.CreatureId;
                        }
                    }
                    else
                    {
                        DebugLogger.Log($"  WARNING: No stored bench index to restore, clearing selection");
                        CreatureInfoUI.SelectedBenchCreatureId = null;
                        CreatureInfoUI.SelectedBenchIndex = null;
                    }
                    CreatureInfoUI.SelectedInstanceId = null;
                }
                _dragFromStandCreatureId = null;
                _lastSelectedBenchIndex = null; // Clear after handling release
            }
            else if (_dragFromBoardInstanceId.HasValue)
            {
                var (col, row) = GetTileAtScreenPosition(mouseX, mouseY, vpW, vpH, aspect);
                var unit = _gameManager.Creatures.Instances.FirstOrDefault(i => i.InstanceId == _dragFromBoardInstanceId.Value);
                if (unit != null && unit.BoardCol >= 0 && unit.BoardRow >= 0)
                {
                    if (col >= 0 && row >= 0 && _gameManager.Board.IsInBounds(col, row))
                    {
                        if (col != unit.BoardCol || row != unit.BoardRow)
                            _gameManager.MoveBoardUnit(_dragFromBoardInstanceId.Value, col, row);
                    }
                    else if (IsMouseOverSellZone(mouseX, mouseY))
                    {
                        _gameManager.SellFromBoard(_dragFromBoardInstanceId.Value);
                        CreatureInfoUI.SelectedInstanceId = null;
                    }
                    else
                    {
                        var benchTile = GetBenchTileIndexAtScreen(mouseX, mouseY, vpW, vpH, aspect);
                        if (benchTile.HasValue)
                            _gameManager.RemoveFromBoardToBench(_dragFromBoardInstanceId.Value, benchTile);
                    }
                }
                _dragFromBoardInstanceId = null;
            }
            // If no drag was happening, do nothing on release - selection stays as set on press
        }
        // CRITICAL: Do NOT re-pick on mouse move/drag - selection was set on press and should stay
        // This prevents selection from jumping to different units while mouse is held down
    }

    /// <summary>Ray-AABB intersection using the slab method. Returns intersection distance t, or null if no intersection.</summary>
    /// <param name="rayOrigin">Ray origin point in world space</param>
    /// <param name="rayDir">Ray direction vector (should be normalized)</param>
    /// <param name="boxCenter">Center of the AABB in world space</param>
    /// <param name="boxHalfExtents">Half-extents of the AABB (half-width, half-height, half-depth)</param>
    /// <returns>Intersection distance t along the ray (t >= 0), or null if no intersection</returns>
    private float? RayAABBIntersection(Vector3 rayOrigin, Vector3 rayDir, Vector3 boxCenter, Vector3 boxHalfExtents)
    {
        // Calculate AABB bounds
        Vector3 min = boxCenter - boxHalfExtents;
        Vector3 max = boxCenter + boxHalfExtents;
        
        // Slab method: test intersection with each pair of parallel planes
        float tMin = 0.0f; // Minimum t (entry point)
        float tMax = float.MaxValue; // Maximum t (exit point)
        
        // Test each axis (X, Y, Z)
        for (int axis = 0; axis < 3; axis++)
        {
            float rayDirAxis = axis == 0 ? rayDir.X : (axis == 1 ? rayDir.Y : rayDir.Z);
            float rayOriginAxis = axis == 0 ? rayOrigin.X : (axis == 1 ? rayOrigin.Y : rayOrigin.Z);
            float minAxis = axis == 0 ? min.X : (axis == 1 ? min.Y : min.Z);
            float maxAxis = axis == 0 ? max.X : (axis == 1 ? max.Y : max.Z);
            
            if (Math.Abs(rayDirAxis) < 0.0001f)
            {
                // Ray is parallel to this slab - check if origin is inside the slab
                if (rayOriginAxis < minAxis || rayOriginAxis > maxAxis)
                    return null; // Ray is outside the AABB
                // If inside, continue to next axis
            }
            else
            {
                // Calculate intersection distances for this slab
                float invDir = 1.0f / rayDirAxis;
                float t1 = (minAxis - rayOriginAxis) * invDir;
                float t2 = (maxAxis - rayOriginAxis) * invDir;
                
                // Ensure t1 is the near intersection and t2 is the far intersection
                if (t1 > t2)
                {
                    float temp = t1;
                    t1 = t2;
                    t2 = temp;
                }
                
                // Update overall intersection interval
                if (t1 > tMin) tMin = t1;
                if (t2 < tMax) tMax = t2;
                
                // Early exit: if intervals don't overlap, no intersection
                if (tMin > tMax)
                    return null;
            }
        }
        
        // Check if intersection is in front of the ray origin
        if (tMin < 0 && tMax < 0)
            return null; // AABB is completely behind the ray
        
        // Return the entry point (closest intersection in front of origin)
        float t = tMin >= 0 ? tMin : tMax;
        return t >= 0 ? t : null;
    }

    /// <summary>Raycast against stand cubes using proper ray-AABB intersection; return (creatureId, benchIndex) for closest hit, or null.</summary>
    /// <remarks>Uses actual SceneObject positions and scales to ensure picking matches rendering exactly.
    /// Works correctly regardless of camera position because ray and AABB are both in world space.
    /// Uses screen distance as primary selector (like board units) to correctly pick identical units next to each other.</remarks>
    private (string creatureId, int index)? GetStandCreatureAtScreen(float screenX, float screenY, int vpW, int vpH, float aspect)
    {
        // Get ray from camera through mouse position (in world space)
        var (origin, direction) = _camera.GetRayFromScreen(screenX, screenY, vpW, vpH, aspect);
        
        // Get view and projection matrices for world-to-screen conversion
        Matrix4 view = _camera.ViewMatrix;
        Matrix4 proj = _camera.GetProjectionMatrix(aspect);

        // Collect all hits first, then select the best one based on screen distance
        // This ensures we always pick the bench unit closest to the click point, regardless of iteration order
        List<(int index, string creatureId, float t, float screenDist)> hits = new List<(int, string, float, float)>();

        DebugLogger.Log($"  Picking: screen=({screenX:F1},{screenY:F1}), rayOrigin=({origin.X:F2},{origin.Y:F2},{origin.Z:F2}), rayDir=({direction.X:F3},{direction.Y:F3},{direction.Z:F3})");
        DebugLogger.Log($"  Checking 10 bench tiles:");
        
        for (int i = 0; i < ShopSystem.MaxBenchSize; i++)
        {
            var slot = _gameManager.Shop.GetBenchSlot(i);
            var sceneObj = _gameManager.GetStandSceneObject(i);
            if (sceneObj == null)
            {
                DebugLogger.Log($"    [{i}] (empty): SceneObject is null, skipping");
                continue;
            }
            string cid = slot?.CreatureId ?? "empty";
            // Use actual rendered position and scale (these match what's displayed)
            Vector3 center = sceneObj.Position;
            Vector3 scale = sceneObj.Scale;
            
            Vector3 halfExtents = new Vector3(scale.X * 0.5f, scale.Y * 0.5f, scale.Z * 0.5f);
            Vector3 min = center - halfExtents;
            Vector3 max = center + halfExtents;
            DebugLogger.Log($"    [{i}] {cid}: center=({center.X:F2},{center.Y:F2},{center.Z:F2}), scale=({scale.X:F2}), AABB=[({min.X:F2},{min.Y:F2},{min.Z:F2}) to ({max.X:F2},{max.Y:F2},{max.Z:F2})]");
            
            float? t = RayAABBIntersection(origin, direction, center, halfExtents);
            
            if (t.HasValue && t.Value >= 0)
            {
                var screenPos = UnitNameLabels.WorldToScreen(center, view, proj, vpW, vpH);
                float screenDist = float.MaxValue;
                if (screenPos.HasValue)
                {
                    float dx = screenPos.Value.X - screenX;
                    float dy = screenPos.Value.Y - screenY;
                    screenDist = MathF.Sqrt(dx * dx + dy * dy);
                }
                hits.Add((i, cid, t.Value, screenDist));
                DebugLogger.Log($"    [{i}] {cid}: HIT! center=({center.X:F2},{center.Y:F2},{center.Z:F2}), scale=({scale.X:F2}), t={t.Value:F2}, screenDist={screenDist:F1}");
            }
            else
            {
                DebugLogger.Log($"    [{i}] {cid}: NO HIT (t={t?.ToString() ?? "null"})");
            }
        }
        
        // Now select the best hit: always prefer the one with smallest screen distance
        // This ensures we pick the bench unit whose center is closest to the click point on screen
        (string creatureId, int index)? best = null;
        if (hits.Count > 0)
        {
            // Sort by screen distance (primary), then by t (secondary)
            hits.Sort((a, b) => 
            {
                int screenDistCompare = a.screenDist.CompareTo(b.screenDist);
                if (Math.Abs(screenDistCompare) > 0.1f) // If screen distances differ significantly
                    return screenDistCompare;
                return a.t.CompareTo(b.t); // Otherwise use t as tiebreaker
            });
            
            var bestHit = hits[0];
            best = (bestHit.creatureId, bestHit.index);
            
            DebugLogger.Log($"  === BENCH SELECTION RESULT === Selected: {bestHit.creatureId} at index {bestHit.index}, screenDist={bestHit.screenDist:F1}, t={bestHit.t:F2}");
            if (hits.Count > 1)
            {
                DebugLogger.Log($"  Other hits (not selected):");
                for (int i = 1; i < hits.Count; i++)
                {
                    var other = hits[i];
                    DebugLogger.Log($"    [{other.index}] {other.creatureId}, screenDist={other.screenDist:F1}, t={other.t:F2}");
                }
            }
        }
        else
        {
            DebugLogger.Log($"  RESULT: No hit");
        }
        
        return best;
    }

    /// <summary>Raycast from screen; return InstanceId of closest alive creature hit (ray-AABB), or null.</summary>
    /// <remarks>Uses proper ray-AABB intersection for accurate picking, especially when units are close together.
    /// Uses CreatureInstance.Position directly - this is the source of truth.
    /// For identical units next to each other, uses 2D screen distance from click point as tiebreaker.</remarks>
    private int? GetCreatureAtScreenPosition(float screenX, float screenY, int vpW, int vpH, float aspect)
    {
        // Use current camera state - ensure aspect ratio matches rendering
        var (origin, direction) = _camera.GetRayFromScreen(screenX, screenY, vpW, vpH, aspect);
        int? best = null;
        float bestT = float.MaxValue;
        float bestScreenDist = float.MaxValue; // 2D screen distance from click point for tiebreaking

        // Get view and projection matrices for world-to-screen conversion
        Matrix4 view = _camera.ViewMatrix;
        Matrix4 proj = _camera.GetProjectionMatrix(aspect);

        // Log all units being checked for debugging
        var allUnits = _gameManager!.Creatures.GetAlive(null).ToList();
        DebugLogger.Log($"=== GetCreatureAtScreenPosition START === screen=({screenX:F1},{screenY:F1}), checking {allUnits.Count} units:");
        for (int i = 0; i < allUnits.Count; i++)
        {
            var inst = allUnits[i];
            DebugLogger.Log($"  Unit[{i}] {inst.Data.GetDisplayName(inst.StarLevel)} (instanceId={inst.InstanceId}) at pos=({inst.Position.X:F2},{inst.Position.Y:F2},{inst.Position.Z:F2})");
        }
        
        // Collect all hits first, then select the best one based on screen distance
        // This ensures we always pick the unit closest to the click point, regardless of iteration order
        List<(CreatureInstance inst, float t, float screenDist)> hits = new List<(CreatureInstance, float, float)>();
        
        int unitCount = 0;
        foreach (var inst in allUnits)
        {
            unitCount++;
            // Use CreatureInstance.Position directly - this is the authoritative position
            Vector3 unitPosition = inst.Position;
            
            // Get scale from SceneObject if available (for AABB size), but position from instance
            var sceneObj = _gameManager.Creatures.GetSceneObject(inst.InstanceId);
            Vector3 scale = sceneObj != null ? sceneObj.Scale : new Vector3(1f, 1f, 1f);
            
            // Calculate half-extents for AABB (unit is roughly a cube)
            Vector3 halfExtents = new Vector3(scale.X * 0.5f, scale.Y * 0.5f, scale.Z * 0.5f);
            
            // Test ray-AABB intersection (same method as bench units - more accurate)
            float? t = RayAABBIntersection(origin, direction, unitPosition, halfExtents);
            
            if (t.HasValue && t.Value >= 0)
            {
                // Project unit center to screen space and calculate 2D distance from click point
                // This is the most accurate way to determine which unit is closest to where user clicked
                var screenPos = UnitNameLabels.WorldToScreen(unitPosition, view, proj, vpW, vpH);
                float screenDist = float.MaxValue;
                if (screenPos.HasValue)
                {
                    float dx = screenPos.Value.X - screenX;
                    float dy = screenPos.Value.Y - screenY;
                    screenDist = MathF.Sqrt(dx * dx + dy * dy);
                }
                else
                {
                    // If screen position is null, use a very large distance
                    screenDist = float.MaxValue;
                }
                
                // Store this hit for later selection
                hits.Add((inst, t.Value, screenDist));
                
                DebugLogger.Log($"  Unit[{unitCount}] {inst.Data.GetDisplayName(inst.StarLevel)} (id={inst.InstanceId}): HIT! pos=({unitPosition.X:F2},{unitPosition.Y:F2},{unitPosition.Z:F2}), t={t.Value:F2}, screenDist={screenDist:F1}");
            }
            else
            {
                DebugLogger.Log($"  Unit[{unitCount}] {inst.Data.GetDisplayName(inst.StarLevel)} (id={inst.InstanceId}): NO HIT (t={t?.ToString() ?? "null"})");
            }
        }
        
        // Now select the best hit: always prefer the one with smallest screen distance
        // This ensures we pick the unit whose center is closest to the click point on screen
        if (hits.Count > 0)
        {
            // Sort by screen distance (primary), then by t (secondary)
            hits.Sort((a, b) => 
            {
                int screenDistCompare = a.screenDist.CompareTo(b.screenDist);
                if (Math.Abs(screenDistCompare) > 0.1f) // If screen distances differ significantly
                    return screenDistCompare;
                return a.t.CompareTo(b.t); // Otherwise use t as tiebreaker
            });
            
            var bestHit = hits[0];
            best = bestHit.inst.InstanceId;
            bestT = bestHit.t;
            bestScreenDist = bestHit.screenDist;
            
            DebugLogger.Log($"=== SELECTION RESULT === Selected: {bestHit.inst.Data.GetDisplayName(bestHit.inst.StarLevel)} (instanceId={bestHit.inst.InstanceId}) at pos=({bestHit.inst.Position.X:F2},{bestHit.inst.Position.Y:F2},{bestHit.inst.Position.Z:F2}), screenDist={bestHit.screenDist:F1}, t={bestHit.t:F2}");
            if (hits.Count > 1)
            {
                DebugLogger.Log($"  Other hits (not selected):");
                for (int i = 1; i < hits.Count; i++)
                {
                    var other = hits[i];
                    DebugLogger.Log($"    [{i}] {other.inst.Data.GetDisplayName(other.inst.StarLevel)} (instanceId={other.inst.InstanceId}) at pos=({other.inst.Position.X:F2},{other.inst.Position.Y:F2},{other.inst.Position.Z:F2}), screenDist={other.screenDist:F1}, t={other.t:F2}");
                }
            }
        }
        
        if (best.HasValue)
        {
            var selectedInst = allUnits.FirstOrDefault(i => i.InstanceId == best.Value);
            string selectedInfo = selectedInst != null 
                ? $"{selectedInst.Data.GetDisplayName(selectedInst.StarLevel)} (instanceId={best.Value}) at pos=({selectedInst.Position.X:F2},{selectedInst.Position.Y:F2},{selectedInst.Position.Z:F2})"
                : $"instanceId={best.Value}";
            DebugLogger.Log($"=== GetCreatureAtScreenPosition RESULT === SELECTED: {selectedInfo}");
        }
        else
            DebugLogger.Log($"=== GetCreatureAtScreenPosition RESULT === NO HIT");
        return best;
    }
    
    /// <summary>
    /// Start a PvP match asynchronously.
    /// </summary>
    private async Task StartPvPMatchAsync()
    {
        if (_matchmakingService == null || _matchSyncService == null || _botManager == null || _currentUserId == null)
        {
            DebugLogger.Log("ERROR: PvP services not initialized!");
            _matchmakingError = "PvP services not initialized";
            _isFindingMatch = false;
            return;
        }
        
        try
        {
            DebugLogger.Log("Starting PvP match...");
            DebugLogger.Log($"User ID: {_currentUserId}");
            
            // Test Supabase connection first
            DebugLogger.Log("Testing Supabase connection...");
            var client = SupabaseClient.Instance;
            DebugLogger.Log("Supabase client created");
            
            var (matchId, playerId, matchState) = await PvPMatchManager.StartMatch(
                _matchmakingService,
                _matchSyncService,
                _botManager,
                _currentUserId
            );
            
            DebugLogger.Log($"Match created! Match ID: {matchId}, Player ID: {playerId}");
            
            // Wait a moment for the match to start (if it filled up)
            await Task.Delay(500);
            
            // Refresh match state to get the latest timer
            var refreshedState = await _matchmakingService.GetMatchState(matchId, playerId);
            if (refreshedState != null)
            {
                matchState = refreshedState;
                DebugLogger.Log($"Refreshed match state - Shop phase end time: {matchState.ShopPhaseEndTime}");
            }
            
            _currentMatchId = matchId;
            _currentPlayerId = playerId;
            _currentMatchState = matchState;
            _isInPvPMatch = true;
            _isFindingMatch = false;
            
            BattleLog.Clear(); // Fresh log for this match
            
            // Schedule game initialization on main thread to avoid Scene modification conflicts
            // We'll do this in OnUpdateFrame to ensure we're on the main thread
            _pendingGameInitialization = true;
            
            // Update lobby UI immediately
            LobbyUI.SetMatchState(matchState);
            
            DebugLogger.Log($"PvP match started! Match ID: {matchId}, Player ID: {playerId}");
            DebugLogger.Log($"Match has {matchState.Players.Count} players");
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error starting PvP match: {ex.Message}");
            DebugLogger.Log($"Stack trace: {ex.StackTrace}");
            _matchmakingError = $"{ex.Message}\n\nCheck debug_picking.log for details";
            _isFindingMatch = false;
        }
    }
    
    /// <summary>
    /// Update match state from Supabase asynchronously.
    /// </summary>
    private async Task AdvanceRoundAndRefreshMatchStateAsync()
    {
        if (_matchmakingService == null || _currentMatchId == null || _currentPlayerId == null) return;
        try
        {
            await _matchmakingService.AdvanceToNextRound(_currentMatchId);
            var updatedState = await PvPMatchManager.UpdateMatchState(
                _matchmakingService,
                _currentMatchId,
                _currentPlayerId
            );
            if (updatedState != null)
            {
                _currentMatchState = updatedState;
                LobbyUI.SetMatchState(updatedState);
                if (_gameManager != null && _matchSyncService != null)
                {
                    _gameManager.SetPvPMatch(_matchSyncService, updatedState);
                    _botManager?.SetMatchState(updatedState);
                }
                DebugLogger.Log($"Advanced to round {updatedState.CurrentRound}, 30s shop timer started");
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"AdvanceRoundAndRefreshMatchState failed: {ex.Message}");
        }
    }

    /// <summary>Build pairings from match state. Uses all 8 players (human + bots); each appears in exactly one pairing.</summary>
    private static List<MatchPairing> BuildPairingsFromMatchState(MatchState state)
    {
        var list = new List<MatchPairing>();
        if (state?.Players == null || string.IsNullOrEmpty(state.MatchId)) return list;
        var active = state.Players
            .Where(p => p != null && !p.IsEliminated && !string.IsNullOrEmpty(p.Id))
            .OrderBy(_ => Guid.NewGuid())
            .ToList();
        if (active.Count != 8)
            DebugLogger.Log($"BuildPairingsFromMatchState: expected 8 players (you + 7 bots), got {active.Count}");
        for (int i = 0; i + 1 < active.Count; i += 2)
        {
            list.Add(new MatchPairing
            {
                MatchId = state.MatchId,
                Round = state.CurrentRound,
                Player1Id = active[i].Id,
                Player2Id = active[i + 1].Id
            });
        }
        return list;
    }

    private async Task SaveBotsThenSignalCombatAsync()
    {
        if (_botManager == null || _currentMatchId == null || _currentMatchState == null) return;
        List<MatchPairing>? pairings = null;
        int round = _currentMatchState.CurrentRound;
        bool isPvERound = round <= 3 || (round > 3 && (round - 3) % 7 == 0);
        try
        {
            // Rounds 1–3 (and stage PvE rounds): no PvP pairings; everyone fights PvE mobs
            if (!isPvERound && _matchmakingService != null)
            {
                var (pairingsOk, created) = await _matchmakingService.CreateCombatPairings(_currentMatchId, round);
                if (pairingsOk && created.Count > 0)
                {
                    pairings = created;
                    _pairingsForCombat = pairings;
                    DebugLogger.Log($"Created {pairings.Count} pairings for round {round}");
                }
                else if (pairings == null || pairings.Count == 0)
                {
                    var built = BuildPairingsFromMatchState(_currentMatchState);
                    if (built.Count > 0)
                    {
                        await _matchmakingService.InsertPairings(_currentMatchId, round, built);
                        pairings = built;
                        _pairingsForCombat = pairings;
                        DebugLogger.Log($"Fallback: built and inserted {pairings.Count} pairings for round {round}");
                    }
                }
            }
            else if (isPvERound)
            {
                _pairingsForCombat = null;
                DebugLogger.Log($"PvE round {round}: no pairings, human and bots fight mobs only");
            }
            await _botManager.SaveAllBotStatesAsync(_currentMatchId, _currentMatchState.CurrentRound);
            if (_matchmakingService != null)
            {
                var updated = await _matchmakingService.GetMatchState(_currentMatchId, _currentPlayerId ?? "");
                if (updated != null)
                {
                    if (pairings != null && pairings.Count > 0)
                    {
                        var otherRounds = updated.Pairings.Where(p => p.Round != updated.CurrentRound).ToList();
                        updated.Pairings = pairings.Concat(otherRounds).ToList();
                    }
                    _currentMatchState = updated;
                    _gameManager?.SetPvPMatch(_matchSyncService, updated);
                    _botManager?.SetMatchState(updated);
                    LobbyUI.SetMatchState(updated);
                }
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"SaveBotsThenSignalCombat failed: {ex.Message}; starting combat anyway.");
        }
        finally
        {
            _startCombatThisFrame = true; // set last so main thread sees _pairingsForCombat when it reads this
        }
    }

    private static string PairingKey(int round, string p1, string p2)
    {
        if (string.CompareOrdinal(p1, p2) > 0) (p1, p2) = (p2, p1);
        return $"{round}:{p1}:{p2}";
    }

    private static bool IsRoundPvE(int round) => round <= 3 || (round > 3 && (round - 3) % 7 == 0);

    private void RegisterPairingCompletedCallbacks()
    {
        if (_gameManager == null || _botManager == null) return;
        _gameManager.OnPvPPairingCompleted = (round, p1, p2) =>
        {
            _completedPairingsThisRound.Add(PairingKey(round, p1, p2));
        };
        _botManager.OnBotPairingCompleted = (round, p1, p2) =>
        {
            _completedPairingsThisRound.Add(PairingKey(round, p1, p2));
        };
        _gameManager.OnPvECombatCompleted = (round, playerId) =>
        {
            if (round == _combatRoundWeAreWaitingFor) _completedPvEThisRound.Add(playerId);
        };
        _botManager.OnPvECombatCompleted = (round, playerId) =>
        {
            if (round == _combatRoundWeAreWaitingFor) _completedPvEThisRound.Add(playerId);
        };
    }

    private void CheckAllCombatsDoneAndAdvance()
    {
        if (_combatRoundWeAreWaitingFor < 0 || _gameManager == null || !_gameManager.IsPvPMatch) return;
        int round = _combatRoundWeAreWaitingFor;
        bool isPvERound = IsRoundPvE(round);
        if (isPvERound)
        {
            int playerCount = _currentMatchState?.Players?.Count ?? 8;
            if (_completedPvEThisRound.Count < playerCount) return;
        }
        else
        {
            if (_completedPairingsThisRound.Count < 4) return;
        }
        _gameManager.TransitionToShopAfterAllCombatsDone();
        _lastGamePhase = GamePhase.Shop; // So we don't trigger justReturnedToShop again and double-advance
        _combatRoundWeAreWaitingFor = -1;
        _completedPairingsThisRound.Clear();
        _completedPvEThisRound.Clear();
        if (_matchmakingService != null && _currentMatchId != null && _currentPlayerId != null)
        {
            _ = AdvanceRoundAndRefreshMatchStateAsync();
            _lastMatchStateUpdate = DateTime.Now;
        }
        DebugLogger.Log(isPvERound ? "All PvE combats done - advancing to shop" : "All 4 pairings done - advancing to shop");
    }

    private async Task UpdateMatchState()
    {
        if (_matchmakingService == null || _currentMatchId == null || _currentPlayerId == null)
            return;
        
        try
        {
            var updatedState = await PvPMatchManager.UpdateMatchState(
                _matchmakingService,
                _currentMatchId,
                _currentPlayerId
            );
            
            if (updatedState != null)
            {
                _currentMatchState = updatedState;
                LobbyUI.SetMatchState(updatedState);
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Log($"Error updating match state: {ex.Message}");
        }
    }
}
