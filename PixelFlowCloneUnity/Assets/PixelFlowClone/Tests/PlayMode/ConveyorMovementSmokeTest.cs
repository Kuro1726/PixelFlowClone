using PixelFlowClone.Core;
using PixelFlowClone.Data;
using PixelFlowClone.Entities;
using PixelFlowClone.Managers;
using PixelFlowClone.Utils;
using UnityEngine;

/// <summary>
/// Play Mode harness: Level_001 grid + waiting spawn.
/// Taps go through <see cref="InputManager"/> (P2-11).
/// </summary>
public class ConveyorMovementSmokeTest : MonoBehaviour
{
    [SerializeField] private LevelDataSO _level;
    [SerializeField] private GameConfigSO _config;

    private void OnEnable()
    {
        GameEvents.OnBlockConsumed += HandleBlockConsumed;
        GameEvents.OnCollectorLapComplete += HandleLapComplete;
        GameEvents.OnCollectorExited += HandleCollectorExited;
        GameEvents.OnConveyorCountChanged += HandleConveyorCountChanged;
        GameEvents.OnQueueCountChanged += HandleQueueCountChanged;
    }

    private void OnDisable()
    {
        GameEvents.OnBlockConsumed -= HandleBlockConsumed;
        GameEvents.OnCollectorLapComplete -= HandleLapComplete;
        GameEvents.OnCollectorExited -= HandleCollectorExited;
        GameEvents.OnConveyorCountChanged -= HandleConveyorCountChanged;
        GameEvents.OnQueueCountChanged -= HandleQueueCountChanged;
    }

    private void Start()
    {
        // Menu → Play already selected a level; skip harness spawn so LevelManager.Apply owns the scene.
        if (LevelManager.HasInstance && LevelManager.Instance.CurrentLevel != null)
        {
            Debug.Log("[SmokeTest] Skipped auto-spawn — LevelManager CurrentLevel is set.");
            return;
        }

        if (!ValidateSetup())
            return;

        RunSmokeTest();
    }

    private void RunSmokeTest()
    {
        EnsureInputManager();
        PersistentManagers.EnsureGameManager();
        PersistentManagers.EnsureLevelManager(_level);

        if (GameplayContext.Instance == null || GameplayContext.Instance.Queue == null)
        {
            Debug.LogError("[SmokeTest] QueueManager missing — assign Waiting on QueueManager and add component.");
            return;
        }

        // Bind authored conveyor path; grid fits into fixed playfield (no path rebuild).
        GameplayContext.Instance.Conveyor.ConfigureFromLevel(
            _level,
            GameplayContext.Instance.Conveyor.PathRoot,
            _config);
        PoolManager.Instance.Prewarm(_level, _config);
        GameplayContext.Instance.Queue.LoadLevel(_level);
        GameplayContext.Instance.Grid.SpawnGrid(_level);
        if (Camera.main != null && GameplayContext.Instance != null && GameplayContext.Instance.Grid != null)
        {
            float waitingY = GameplayContext.Instance.Queue.Waiting != null
                ? GameplayContext.Instance.Queue.Waiting.StackAnchorWorld.y
                : LevelLayout.GetWaitingStackWorldPosition(_level).y;
            LevelLayout.FitCameraToPlayfield(
                Camera.main,
                GameplayContext.Instance.Grid.GridCenterWorld,
                GameplayContext.Instance.Grid.PlayfieldSize,
                waitingY,
                _config);
        }
        Debug.Log(
            $"[SmokeTest] Spawned grid RemainingBlocks={GameplayContext.Instance.Grid.RemainingBlocks}, " +
            $"waiting={GameplayContext.Instance.Queue.Waiting?.Count ?? 0}. " +
            "Tap front waiting / queue units via InputManager.");
    }

    private bool ValidateSetup()
    {
        if (_level == null)
        {
            Debug.LogError(
                "[SmokeTest] Level is not assigned. Drag Level_001.asset onto TestHarness → Level.");
            return false;
        }

        if (_config == null)
        {
            Debug.LogError(
                "[SmokeTest] Config is not assigned. Drag GameConfig.asset onto TestHarness → Config.");
            return false;
        }

        if (!PoolManager.HasInstance)
        {
            Debug.LogError("[SmokeTest] PoolManager missing. Add PoolManager with PF_CollectorUnit + PF_PixelBlock.");
            return false;
        }

        if (GameplayContext.Instance == null || GameplayContext.Instance.Conveyor == null)
        {
            Debug.LogError("[SmokeTest] ConveyorPathManager missing.");
            return false;
        }

        if (GameplayContext.Instance == null || GameplayContext.Instance.Grid == null)
        {
            Debug.LogError("[SmokeTest] GridManager missing.");
            return false;
        }

        return true;
    }

    private static void EnsureInputManager()
    {
        if (InputManager.HasInstance)
            return;

        var go = new GameObject("InputManager");
        go.AddComponent<InputManager>();
        Debug.Log("[SmokeTest] Created InputManager at runtime.");
    }

    private void HandleBlockConsumed(Vector3 worldPosition, ColorId color)
    {
        int remaining = GameplayContext.Instance != null && GameplayContext.Instance.Grid != null ? GameplayContext.Instance.Grid.RemainingBlocks : -1;
        Debug.Log($"[SmokeTest] Block consumed at {worldPosition} ({color}). RemainingBlocks={remaining}");
    }

    private static void HandleLapComplete(CollectorUnit unit)
    {
        Debug.Log($"[SmokeTest] Lap complete: color={unit.Color}, capacity={unit.Capacity}");
    }

    private static void HandleCollectorExited(CollectorUnit unit)
    {
        Debug.Log($"[SmokeTest] Collector exited: color={unit.Color}");
    }

    private static void HandleConveyorCountChanged(int active, int max)
    {
        Debug.Log($"[SmokeTest] Conveyor count: {active}/{max}");
    }

    private static void HandleQueueCountChanged(int occupied, int max)
    {
        Debug.Log($"[SmokeTest] Queue count: {occupied}/{max}");
    }
}
