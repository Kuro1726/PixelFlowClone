using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using PixelFlowClone.Conveyor;
using PixelFlowClone.Core;
using PixelFlowClone.Data;
using PixelFlowClone.Queue;
using PixelFlowClone.Utils;
using TMPro;
using UnityEngine;

namespace PixelFlowClone.Entities
{
    /// <summary>
    /// Collector entity that travels the conveyor and consumes matching blocks.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(SpriteRenderer))]
    public class CollectorUnit : MonoBehaviour, ITappable
    {
        private const string MovementVisualName = "MovementVisualPivot";
        private const string ShotShakeVisualName = "ShotShakeVisual";

        [SerializeField] private Rigidbody2D _rigidbody;
        [SerializeField] private SpriteRenderer _spriteRenderer;
        [SerializeField] private TMP_Text _capacityLabel;
        [SerializeField] private float _exitDuration = 0.35f;
        [SerializeField] private float _exitFlyDistance = 1.75f;
        [SerializeField] private float _rejectShakeDuration = 0.28f;
        [SerializeField] private float _rejectShakeAmplitude = 0.18f;
        [Tooltip("World degrees the sprite nose points at local rotation 0. Right=0, Up=90, Left=180, Down=-90.")]
        [SerializeField] private float _spriteNoseAngleAtRest = 90f;
        [Tooltip("Seconds used to blend the collector's rotation while turning on the conveyor.")]
        [SerializeField] [Min(0f)] private float _turnSmoothTime = 0.12f;
        [Header("Dispatch Jump")]
        [SerializeField] [Min(0.01f)] private float _dispatchJumpDuration = 0.46f;
        [SerializeField] [Min(0f)] private float _dispatchJumpHeight = 0.7f;
        [SerializeField] [Range(0.5f, 1f)] private float _dispatchTakeoffSquash = 0.84f;
        [Header("Consume Feedback")]
        [SerializeField] [Min(0.01f)] private float _consumeShakeDuration =
            CollectorShotShakeAnimation.DefaultDurationSeconds;
        [SerializeField] [Min(0f)] private float _consumeShakeAmplitude =
            CollectorShotShakeAnimation.DefaultAmplitude;
        [SerializeField] [Min(0f)] private float _consumeRecoilDistance = 0.09f;
        [SerializeField] [Min(1)] private int _consumeShakeVibrato =
            (int)CollectorShotShakeAnimation.DefaultOscillations;
        [SerializeField] [Range(0f, 90f)] private float _consumeShakeRandomness = 22f;

        private readonly CollectorStateMachine _stateMachine = new();
        private Coroutine _exitRoutine;
        private Coroutine _rejectShakeRoutine;
        private Vector3 _defaultScale = Vector3.one;
        private Vector3 _capacityLabelWorldOffset;
        private Vector3 _rejectShakeOrigin;
        private float _exitDurationOverride = -1f;
        private float _exitFlyDistanceOverride = -1f;
        private bool _hasExitFlyDirectionOverride;
        private Vector2 _exitFlyDirectionOverride = Vector2.zero;
        private bool _isOnRoundedCorner;
        private Transform _movementVisual;
        private Vector3 _movementVisualRestLocalPosition;
        private Quaternion _movementVisualRestLocalRotation = Quaternion.identity;
        private Vector3 _movementVisualRestLocalScale = Vector3.one;
        private Transform _shotShakeVisual;
        private Vector3 _shotShakeRestLocalPosition;
        private Sequence _dispatchJumpSequence;
        private Sequence _shotShakeSequence;
        private bool _isDispatchJumpActive;
        /// <summary>After first successful consume this lap, face inward until lap ends.</summary>
        private bool _faceInwardForRestOfLap;
        private bool _hasFacingTarget;
        private float _currentFacingAngle;
        private float _targetFacingAngle;

        private float _turnAngularVelocity;
        public static event Action<CollectorUnit> Tapped;
        public static event Action<CollectorUnit, Vector2, Vector2> MovementAdvanced;
        public static event Action<CollectorUnit> ConsumePreviewRequested;
        public static event Action<CollectorUnit, float> ConsumeSuppressed;
        public static event Action<CollectorUnit> LapCompleted;
        public static event Action<CollectorUnit> ExitCompleted;

        public ColorId Color { get; private set; }
        public int Capacity { get; private set; }
        public CollectorState State => _stateMachine.CurrentState;

        public Rigidbody2D Body => _rigidbody;

        /// <summary>Cardinal gameplay direction used for lane selection and perpendicular raycasts.</summary>
        public Vector2 CurrentMoveDirection { get; private set; } = Vector2.right;

        public bool IsOnRoundedCorner => _isOnRoundedCorner;

        public bool TrySetState(CollectorState target) => _stateMachine.TryTransition(target);

        public void ForceState(CollectorState state)
        {
            _stateMachine.ResetTo(state);
            if (state == CollectorState.InWaitingStack || state == CollectorState.InQueueSlot)
                ResetFacing();
        }

        /// <summary>
        /// Player tap. Waiting stack → direct to conveyor; queue slot → manual re-dispatch.
        /// Front-of-stack / slot ownership are enforced by the collector flow coordinator (P2-05+).
        /// </summary>
        public void OnTap()
        {
            if (_dispatchJumpSequence != null)
                return;

            Debug.Log($"[CollectorUnit] OnTap color={Color} capacity={Capacity} state={State}");
            Tapped?.Invoke(this);
        }

        /// <summary>
        /// P3-20: brief horizontal shake when conveyor dispatch is rejected.
        /// </summary>
        public void PlayRejectShake()
        {
            if (State == CollectorState.Exiting || State == CollectorState.Pooled)
                return;

            if (!isActiveAndEnabled)
                return;

            if (_rejectShakeRoutine != null)
            {
                StopCoroutine(_rejectShakeRoutine);
                transform.position = _rejectShakeOrigin;
                _rejectShakeRoutine = null;
            }

            _rejectShakeOrigin = transform.position;
            _rejectShakeRoutine = StartCoroutine(RejectShakeSequence());
        }

        private IEnumerator RejectShakeSequence()
        {
            float duration = Mathf.Max(0.05f, _rejectShakeDuration);
            float amplitude = Mathf.Max(0.01f, _rejectShakeAmplitude);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / duration);
                float damping = 1f - u;
                float offset = Mathf.Sin(elapsed * 55f) * amplitude * damping;
                transform.position = _rejectShakeOrigin + new Vector3(offset, 0f, 0f);
                yield return null;
            }

            transform.position = _rejectShakeOrigin;
            _rejectShakeRoutine = null;
        }

        private void Reset()
        {
            _rigidbody = GetComponent<Rigidbody2D>();
            _spriteRenderer = GetComponent<SpriteRenderer>();
        }

        private void Awake()
        {
            if (_rigidbody == null) _rigidbody = GetComponent<Rigidbody2D>();
            if (_spriteRenderer == null) _spriteRenderer = GetComponent<SpriteRenderer>();
            ResolveVisualHierarchy();
            GameplayFontUtility.Apply(_capacityLabel);
            if (_capacityLabel != null)
            {
                Vector2 authoredPosition = _capacityLabel.rectTransform.anchoredPosition;
                _capacityLabelWorldOffset = new Vector3(
                    authoredPosition.x,
                    authoredPosition.y,
                    _capacityLabel.transform.localPosition.z);
            }
            _defaultScale = transform.localScale;
        }

        private void OnDisable()
        {
            ResetDispatchJump();
            ResetShotShake();
        }

        private void OnDestroy()
        {
            ResetDispatchJump();
            ResetShotShake();
        }

        private void FixedUpdate()
        {
            if (State == CollectorState.OnConveyor && !_isDispatchJumpActive)
                ConsumePreviewRequested?.Invoke(this);
        }

        /// <summary>
        /// Configures color and capacity after being pulled from the pool.
        /// </summary>
        public void Initialize(ColorId color, int capacity)
        {
            Color = color;
            Capacity = capacity;

            if (_spriteRenderer != null) _spriteRenderer.color = ColorPalette.ToColor(color);
            RefreshCapacityLabel();
        }

        /// <summary>
        /// Sets both Transform and Rigidbody2D position. Required for kinematic bodies —
        /// assigning transform alone leaves Rigidbody2D.position stale (pool/default),
        /// so raycasts would still fire from the old spot (often near the grid center).
        /// </summary>
        public void SetWorldPosition(Vector2 worldPos)
        {
            transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
            if (_rigidbody == null)
                _rigidbody = GetComponent<Rigidbody2D>();

            if (_rigidbody != null)
            {
                _rigidbody.position = worldPos;
                _rigidbody.velocity = Vector2.zero;
            }
        }

        public void SetMoveDirection(Vector2 direction)
        {
            Vector2 tangent = direction.sqrMagnitude > 0.0001f
                ? direction.normalized
                : Vector2.right;
            CurrentMoveDirection = SnapToCardinal(tangent);
            _isOnRoundedCorner = IsDiagonal(tangent);
        }

        /// <summary>
        /// Call when the unit is placed on the belt: face right (initial path direction).
        /// </summary>
        public void PrepareConveyorFacing()
        {
            _faceInwardForRestOfLap = false;
            _isOnRoundedCorner = false;
            SetFacingTarget(Vector2.right, true);
        }

        public void SuppressConsumeFor(float seconds)
        {
            ConsumeSuppressed?.Invoke(this, seconds);
        }

        public void SetCapacity(int capacity)
        {
            Capacity = Mathf.Max(0, capacity);
            RefreshCapacityLabel();
        }

        public void OnSpawnFromPool()
        {
            ResetDispatchJump();
            ResetShotShake();
            ResetExitOverrides();
            CurrentMoveDirection = Vector2.right;
            _isOnRoundedCorner = false;
            transform.localScale = _defaultScale;
            ResetFacing();
            _exitRoutine = null;
        }

        /// <summary>
        /// Moves toward the current waypoint, then fires one inward raycast per grid lane crossed.
        /// Lane = column index when moving horizontally, row index when moving vertically.
        /// </summary>
        public bool TickMovement(
            float deltaTime,
            IReadOnlyList<ConveyorWaypoint> waypoints,
            ref int waypointListIndex,
            float speed,
            float reachEpsilon)
        {
            if (State != CollectorState.OnConveyor ||
                _rigidbody == null ||
                _isDispatchJumpActive)
                return false;

            if (waypoints == null || waypoints.Count == 0)
                return false;

            Vector2 before = _rigidbody.position;

            waypointListIndex = Mathf.Clamp(waypointListIndex, 0, waypoints.Count - 1);
            Vector2 target = waypoints[waypointListIndex].Position;
            Vector2 toTarget = target - before;
            float distance = toTarget.magnitude;
            bool reachedWaypoint = false;

            if (distance <= reachEpsilon)
            {
                ApplyKinematicPosition(target);
                RefreshConsumeDirection(GetSegmentDirection(waypoints, waypointListIndex));
                AdvanceWaypointIndex(ref waypointListIndex, waypoints.Count);
                reachedWaypoint = true;
            }
            else
            {
                Vector2 dir = toTarget / distance;
                RefreshConsumeDirection(dir);
                float step = speed * deltaTime;
                if (distance <= step)
                {
                    ApplyKinematicPosition(target);
                    AdvanceWaypointIndex(ref waypointListIndex, waypoints.Count);
                    reachedWaypoint = true;
                }
                else
                {
                    ApplyKinematicPosition(before + dir * step);
                }
            }

            Vector2 after = _rigidbody.position;
            TickFacingRotation(deltaTime);
            MovementAdvanced?.Invoke(this, before, after);
            return reachedWaypoint;
        }

        private void RefreshConsumeDirection(Vector2 dir)
        {
            if (dir.sqrMagnitude < 0.0001f)
                return;

            Vector2 tangent = dir.normalized;
            Vector2 cardinalDirection = SnapToCardinal(tangent);
            _isOnRoundedCorner = IsDiagonal(tangent);

            CurrentMoveDirection = cardinalDirection;
            RefreshVisualFacing(tangent);
        }

        private static Vector2 SnapToCardinal(Vector2 direction)
        {
            if (direction.sqrMagnitude < 0.0001f)
                return Vector2.right;

            return Mathf.Abs(direction.x) >= Mathf.Abs(direction.y)
                ? new Vector2(direction.x >= 0f ? 1f : -1f, 0f)
                : new Vector2(0f, direction.y >= 0f ? 1f : -1f);
        }

        private static bool IsDiagonal(Vector2 direction)
        {
            const float axisEpsilon = 0.001f;
            return Mathf.Abs(direction.x) > axisEpsilon && Mathf.Abs(direction.y) > axisEpsilon;
        }

        private static Vector2 RotateLeft90(Vector2 direction)
        {
            return new Vector2(-direction.y, direction.x);
        }

        /// <summary>
        /// Before first shot this lap: face along the belt.
        /// After first successful consume: face left of each waypoint segment until lap ends.
        /// </summary>
        private void RefreshVisualFacing(Vector2 pathDirection)
        {
            Vector2 facingDirection = _faceInwardForRestOfLap
                ? RotateLeft90(pathDirection)
                : pathDirection;
            SetFacingTarget(facingDirection, snapDirection: false);
        }

        public void FaceInwardForRestOfLap(Vector2 inwardDirection)
        {
            if (_faceInwardForRestOfLap || inwardDirection.sqrMagnitude < 0.0001f)
                return;

            _faceInwardForRestOfLap = true;
            SetFacingTarget(inwardDirection, snap: true);
        }

        public void ResetLapFacing()
        {
            _faceInwardForRestOfLap = false;
        }

        /// <summary>
        /// Sets the target sprite nose direction.
        /// </summary>
        private void SetFacingTarget(Vector2 dir, bool snap = false, bool snapDirection = true)
        {
            if (dir.sqrMagnitude < 0.0001f)
                return;

            dir = snapDirection ? SnapToCardinal(dir) : dir.normalized;
            _targetFacingAngle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - _spriteNoseAngleAtRest;
            _hasFacingTarget = true;
            if (snap)
                ApplyFacingAngle(_targetFacingAngle, true);
        }

        private void ResetFacing()
        {
            _faceInwardForRestOfLap = false;
            // Waiting / queue / pool: authored art pose (nose up at rest).
            ApplyFacingAngle(0f, true);
        }

        private void TickFacingRotation(float deltaTime)
        {
            if (!_hasFacingTarget)
                return;

            ApplyFacingAngle(_targetFacingAngle, false, deltaTime);
        }

        private void ApplyFacingAngle(float zDegrees, bool snap = false, float deltaTime = 0f)
        {
            if (snap || _turnSmoothTime <= 0.0001f)
            {
                _turnAngularVelocity = 0f;
                _currentFacingAngle = zDegrees;
            }
            else
            {
                float stepDelta = deltaTime > 0f ? deltaTime : Time.fixedDeltaTime;
                _currentFacingAngle = Mathf.SmoothDampAngle(
                    _currentFacingAngle,
                    zDegrees,
                    ref _turnAngularVelocity,
                    _turnSmoothTime,
                    Mathf.Infinity,
                    stepDelta);
            }

            transform.rotation = Quaternion.Euler(0f, 0f, _currentFacingAngle);
            if (_rigidbody != null)
                _rigidbody.rotation = _currentFacingAngle;

            SnapCapacityLabelAbove();
        }

        private void SnapCapacityLabelAbove()
        {
            if (_capacityLabel == null)
                return;

            Vector3 visualPosition =
                _movementVisual != null ? _movementVisual.position : transform.position;
            _capacityLabel.transform.position = visualPosition + _capacityLabelWorldOffset;
            _capacityLabel.transform.rotation = Quaternion.identity;
        }

        private void ApplyKinematicPosition(Vector2 worldPos)
        {
            if (_rigidbody != null)
            {
                _rigidbody.position = worldPos;
                _rigidbody.MovePosition(worldPos);
            }

            transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
            SnapCapacityLabelAbove();
        }

        private static Vector2 GetSegmentDirection(IReadOnlyList<ConveyorWaypoint> waypoints, int listIndex)
        {
            int nextIndex = (listIndex + 1) % waypoints.Count;
            Vector2 delta = waypoints[nextIndex].Position - waypoints[listIndex].Position;
            return delta.sqrMagnitude > 0.0001f ? delta.normalized : Vector2.right;
        }

        private static void AdvanceWaypointIndex(ref int waypointListIndex, int waypointCount)
        {
            waypointListIndex = (waypointListIndex + 1) % waypointCount;
        }

        /// <summary>Legacy no-op; lane consume runs inside <see cref="TickMovement"/>.</summary>
        public void TryConsumeAlongMovement(Vector2 from, Vector2 to)
        {
        }

        public void TryConsumeBlocks()
        {
            Vector2 pos = _rigidbody != null ? _rigidbody.position : (Vector2)transform.position;
            MovementAdvanced?.Invoke(this, pos, pos);
        }

        public void TryConsumeOnce()
        {
            TryConsumeBlocks();
        }

        /// <summary>
        /// Called when the unit reaches the path's configured lap-complete waypoint.
        /// Capacity == 0 → exit. Otherwise → queue, unless endgame rush keeps it circulating.
        /// </summary>
        public void OnLapComplete()
        {
            ResetLapFacing();
            LapCompleted?.Invoke(this);
        }

        /// <summary>
        /// Transitions OnConveyor → Exiting, leaves the conveyor roster, plays exit tween, then pool-releases.
        /// </summary>
        public bool BeginExit()
        {
            if (State == CollectorState.Exiting || State == CollectorState.Pooled)
                return false;

            if (State == CollectorState.OnConveyor)
            {
                if (!TrySetState(CollectorState.Exiting))
                    return false;
            }
            else if (State == CollectorState.InQueueSlot || State == CollectorState.InWaitingStack)
            {
                ForceState(CollectorState.Exiting);
            }
            else
            {
                return false;
            }

            Capacity = 0;
            RefreshCapacityLabel();

            if (_exitRoutine != null)
                StopCoroutine(_exitRoutine);

            _exitRoutine = StartCoroutine(ExitSequence());
            return true;
        }

        /// <summary>
        /// P3-18: scale-down + fly-off tween before release intent.
        /// </summary>
        private IEnumerator ExitSequence()
        {
            ResolveExitTunables(out float duration, out float flyDistance);

            Vector3 startPos = transform.position;
            Vector3 startScale = transform.localScale;
            UnityEngine.Color startSpriteColor = _spriteRenderer != null
                ? _spriteRenderer.color
                : UnityEngine.Color.white;
            Vector3 flyDir = ResolveExitFlyDirection();
            Vector3 endPos = startPos + flyDir * flyDistance;

            if (_rigidbody != null)
                _rigidbody.simulated = false;

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / duration);
                // Ease-in-out for scale; ease-out for travel so it pops away quickly at the end.
                float scaleT = u * u * (3f - 2f * u);
                float moveT = 1f - (1f - u) * (1f - u);

                transform.position = Vector3.Lerp(startPos, endPos, moveT);
                transform.localScale = Vector3.Lerp(startScale, Vector3.zero, scaleT);

                if (_spriteRenderer != null)
                {
                    UnityEngine.Color c = startSpriteColor;
                    c.a = Mathf.Lerp(startSpriteColor.a, 0f, scaleT);
                    _spriteRenderer.color = c;
                }

                yield return null;
            }

            transform.position = endPos;
            transform.localScale = Vector3.zero;
            if (_spriteRenderer != null)
            {
                UnityEngine.Color c = startSpriteColor;
                c.a = 0f;
                _spriteRenderer.color = c;
            }

            CompleteExitAndRelease();
        }

        private void ResolveExitTunables(out float duration, out float flyDistance)
        {
            duration = _exitDurationOverride > 0.01f
                ? _exitDurationOverride
                : Mathf.Max(0.05f, _exitDuration);
            flyDistance = _exitFlyDistanceOverride >= 0f
                ? _exitFlyDistanceOverride
                : Mathf.Max(0f, _exitFlyDistance);
        }

        private Vector3 ResolveExitFlyDirection()
        {
            if (_hasExitFlyDirectionOverride)
                return new Vector3(_exitFlyDirectionOverride.x, _exitFlyDirectionOverride.y, 0f);

            Vector2 outward = CurrentMoveDirection;
            if (outward.sqrMagnitude < 0.0001f)
                outward = Vector2.up;
            else
                outward.Normalize();

            return new Vector3(outward.x, outward.y, 0f);
        }

        public void ApplyExitTunables(GameConfigSO config)
        {
            _exitDurationOverride = config != null && config.CollectorExitDuration > 0.01f
                ? config.CollectorExitDuration
                : -1f;
            _exitFlyDistanceOverride = config != null && config.CollectorExitFlyDistance >= 0f
                ? config.CollectorExitFlyDistance
                : -1f;
        }

        public void SetExitFlyDirectionFrom(Vector2 playfieldCenter)
        {
            Vector2 fromCenter = (Vector2)transform.position - playfieldCenter;
            if (fromCenter.sqrMagnitude <= 0.0001f)
                return;

            _exitFlyDirectionOverride = fromCenter.normalized;
            _hasExitFlyDirectionOverride = true;
        }

        private void ResetExitOverrides()
        {
            _exitDurationOverride = -1f;
            _exitFlyDistanceOverride = -1f;
            _hasExitFlyDirectionOverride = false;
            _exitFlyDirectionOverride = Vector2.zero;
        }
        private void CompleteExitAndRelease()
        {
            _exitRoutine = null;

            if (_rigidbody != null)
                _rigidbody.simulated = true;

            if (_spriteRenderer != null)
            {
                UnityEngine.Color c = _spriteRenderer.color;
                c.a = 1f;
                _spriteRenderer.color = c;
            }

            if (!TrySetState(CollectorState.Pooled))
                ForceState(CollectorState.Pooled);

            ExitCompleted?.Invoke(this);
        }

        public void ResetFromPool()
        {
            ResetDispatchJump();
            ResetShotShake();
            ResetExitOverrides();

            if (_exitRoutine != null)
            {
                StopCoroutine(_exitRoutine);
                _exitRoutine = null;
            }

            if (_rejectShakeRoutine != null)
            {
                StopCoroutine(_rejectShakeRoutine);
                _rejectShakeRoutine = null;
            }

            Color = ColorId.None;
            Capacity = 0;
            CurrentMoveDirection = Vector2.right;
            transform.localScale = _defaultScale;
            ResetFacing();
            _isOnRoundedCorner = false;
            _stateMachine.ResetTo(CollectorState.Pooled);
            if (_capacityLabel != null) _capacityLabel.text = string.Empty;

            if (_rigidbody != null)
                _rigidbody.simulated = true;

            if (_spriteRenderer != null)
            {
                UnityEngine.Color c = _spriteRenderer.color;
                c.a = 1f;
                _spriteRenderer.color = c;
            }
        }

        private void RefreshCapacityLabel()
        {
            if (_capacityLabel != null)
                _capacityLabel.text = Capacity.ToString();
        }

        private void ResolveVisualHierarchy()
        {
            if (_spriteRenderer == null)
                return;

            _movementVisual = transform.Find(MovementVisualName);
            if (_movementVisual == null)
            {
                var movementObject = new GameObject(MovementVisualName);
                movementObject.layer = gameObject.layer;
                _movementVisual = movementObject.transform;
                _movementVisual.SetParent(transform, false);
            }

            _movementVisualRestLocalPosition = _movementVisual.localPosition;
            _movementVisualRestLocalRotation = _movementVisual.localRotation;
            _movementVisualRestLocalScale = _movementVisual.localScale;
            if (_capacityLabel != null && _capacityLabel.transform.parent != _movementVisual)
                _capacityLabel.transform.SetParent(_movementVisual, true);

            if (_spriteRenderer.transform != transform)
            {
                if (_spriteRenderer.transform.parent != _movementVisual)
                    _spriteRenderer.transform.SetParent(_movementVisual, true);
                CacheShotShakeVisual(_spriteRenderer.transform);
                return;
            }

            Transform existingVisual = _movementVisual.Find(ShotShakeVisualName);
            if (existingVisual == null)
                existingVisual = transform.Find(ShotShakeVisualName);

            if (existingVisual != null &&
                existingVisual.TryGetComponent(out SpriteRenderer existingRenderer))
            {
                if (existingVisual.parent != _movementVisual)
                    existingVisual.SetParent(_movementVisual, true);
                _spriteRenderer.enabled = false;
                _spriteRenderer = existingRenderer;
                CacheShotShakeVisual(existingVisual);
                return;
            }

            SpriteRenderer sourceRenderer = _spriteRenderer;
            var visualObject = new GameObject(ShotShakeVisualName);
            visualObject.layer = gameObject.layer;
            visualObject.transform.SetParent(_movementVisual, false);

            SpriteRenderer visualRenderer = visualObject.AddComponent<SpriteRenderer>();
            CopySpriteRenderer(sourceRenderer, visualRenderer);
            sourceRenderer.enabled = false;

            _spriteRenderer = visualRenderer;
            CacheShotShakeVisual(visualObject.transform);
        }

        private void CacheShotShakeVisual(Transform visual)
        {
            _shotShakeVisual = visual;
            _shotShakeRestLocalPosition = visual.localPosition;
        }

        private static void CopySpriteRenderer(SpriteRenderer source, SpriteRenderer target)
        {
            target.sprite = source.sprite;
            target.color = source.color;
            target.sharedMaterial = source.sharedMaterial;
            target.flipX = source.flipX;
            target.flipY = source.flipY;
            target.drawMode = source.drawMode;
            target.size = source.size;
            target.maskInteraction = source.maskInteraction;
            target.spriteSortPoint = source.spriteSortPoint;
            target.sortingLayerID = source.sortingLayerID;
            target.sortingOrder = source.sortingOrder;
            target.enabled = source.enabled;
        }

        /// <summary>Returns the current pig visual position before gameplay placement changes.</summary>
        public Vector3 GetVisualWorldPosition()
        {
            return _movementVisual != null ? _movementVisual.position : transform.position;
        }

        /// <summary>Returns the current pig facing before gameplay placement changes.</summary>
        public Quaternion GetVisualWorldRotation()
        {
            if (_shotShakeVisual != null)
                return _shotShakeVisual.rotation;

            return _movementVisual != null ? _movementVisual.rotation : transform.rotation;
        }

        /// <summary>
        /// Holds conveyor movement while the pig and capacity label jump from their previous position.
        /// </summary>
        public void PlayDispatchJumpFrom(Vector3 sourceWorldPosition)
        {
            PlayTransferJumpFrom(
                sourceWorldPosition,
                Quaternion.identity,
                landOnConveyor: true);
        }

        /// <summary>
        /// Jumps from the conveyor into a queue slot while rotating smoothly back to the front pose.
        /// </summary>
        public void PlayQueueJumpFrom(
            Vector3 sourceWorldPosition,
            Quaternion sourceWorldRotation)
        {
            PlayTransferJumpFrom(
                sourceWorldPosition,
                sourceWorldRotation,
                landOnConveyor: false);
        }

        private void PlayTransferJumpFrom(
            Vector3 sourceWorldPosition,
            Quaternion sourceWorldRotation,
            bool landOnConveyor)
        {
            if (_movementVisual == null || !isActiveAndEnabled)
                return;

            if (_rejectShakeRoutine != null)
            {
                StopCoroutine(_rejectShakeRoutine);
                _rejectShakeRoutine = null;
            }

            ResetDispatchJump();
            ResetFacing();

            float duration = Mathf.Max(0.01f, _dispatchJumpDuration);
            float jumpHeight = Mathf.Max(0f, _dispatchJumpHeight);
            float takeoffDuration = Mathf.Min(0.09f, duration * 0.25f);
            Vector3 restScale = _movementVisualRestLocalScale;
            Vector3 takeoffScale = new Vector3(
                restScale.x * Mathf.Clamp(_dispatchTakeoffSquash, 0.5f, 1f),
                restScale.y * 1.12f,
                restScale.z);

            _movementVisual.position = sourceWorldPosition;
            _movementVisual.rotation = sourceWorldRotation;
            _movementVisual.localScale = restScale;
            _isDispatchJumpActive = landOnConveyor;
            SnapCapacityLabelAbove();

            Sequence sequence = DOTween.Sequence();
            _dispatchJumpSequence = sequence;

            Tween travelTween = DOTween.To(
                    () => 0f,
                    normalizedTime =>
                    {
                        if (_movementVisual == null)
                            return;

                        Vector3 targetWorldPosition =
                            transform.TransformPoint(_movementVisualRestLocalPosition);
                        Quaternion targetWorldRotation =
                            transform.rotation * _movementVisualRestLocalRotation;
                        float travel = 1f - Mathf.Pow(1f - normalizedTime, 3f);
                        float rotationTravel =
                            0.5f - Mathf.Cos(normalizedTime * Mathf.PI) * 0.5f;
                        Vector3 position = Vector3.LerpUnclamped(
                            sourceWorldPosition,
                            targetWorldPosition,
                            travel);
                        position += Vector3.up *
                                    (Mathf.Sin(normalizedTime * Mathf.PI) * jumpHeight);
                        _movementVisual.position = position;
                        _movementVisual.rotation = Quaternion.SlerpUnclamped(
                            sourceWorldRotation,
                            targetWorldRotation,
                            rotationTravel);
                        SnapCapacityLabelAbove();
                    },
                    1f,
                    duration)
                .SetEase(Ease.Linear);

            sequence.Join(travelTween);
            sequence.Insert(
                0f,
                _movementVisual.DOScale(takeoffScale, takeoffDuration).SetEase(Ease.OutQuad));
            sequence.Insert(
                takeoffDuration,
                _movementVisual
                    .DOScale(restScale, Mathf.Max(0.01f, duration - takeoffDuration))
                    .SetEase(Ease.OutBack));
            sequence.OnUpdate(SnapCapacityLabelAbove);
            sequence.OnComplete(() =>
            {
                if (_dispatchJumpSequence != sequence)
                    return;

                _dispatchJumpSequence = null;
                CompleteTransferLanding(landOnConveyor);
            });
        }

        private void CompleteTransferLanding(bool landOnConveyor)
        {
            if (_movementVisual != null)
            {
                _movementVisual.localPosition = _movementVisualRestLocalPosition;
                _movementVisual.localRotation = _movementVisualRestLocalRotation;
                _movementVisual.localScale = _movementVisualRestLocalScale;
            }

            _isDispatchJumpActive = false;
            _faceInwardForRestOfLap = false;
            if (landOnConveyor && State == CollectorState.OnConveyor)
                SetFacingTarget(CurrentMoveDirection, true);
            else
                ResetFacing();

            SnapCapacityLabelAbove();
        }

        private void ResetDispatchJump()
        {
            if (_dispatchJumpSequence != null)
            {
                _dispatchJumpSequence.Kill(false);
                _dispatchJumpSequence = null;
            }

            _isDispatchJumpActive = false;
            if (_movementVisual == null)
                return;

            _movementVisual.localPosition = _movementVisualRestLocalPosition;
            _movementVisual.localRotation = _movementVisualRestLocalRotation;
            _movementVisual.localScale = _movementVisualRestLocalScale;
            SnapCapacityLabelAbove();
        }

        public void PlayShotShake()
        {
            if (_shotShakeVisual == null || !isActiveAndEnabled)
                return;

            ResetShotShake();

            float duration = Mathf.Max(0.01f, _consumeShakeDuration);
            float recoilDuration = duration * 0.18f;
            float shakeDuration = duration * 0.57f;
            float recoverDuration = Mathf.Max(0.01f, duration - recoilDuration - shakeDuration);
            Vector3 recoilPosition =
                _shotShakeRestLocalPosition +
                Vector3.down * Mathf.Max(0f, _consumeRecoilDistance);
            Vector3 shakeStrength = new Vector3(
                Mathf.Max(0f, _consumeShakeAmplitude),
                Mathf.Max(0f, _consumeShakeAmplitude) * 0.7f,
                0f);

            Sequence sequence = DOTween.Sequence();
            _shotShakeSequence = sequence;
            sequence.Append(
                _shotShakeVisual
                    .DOLocalMove(recoilPosition, recoilDuration)
                    .SetEase(Ease.OutQuad));
            sequence.Append(
                _shotShakeVisual.DOShakePosition(
                    shakeDuration,
                    shakeStrength,
                    Mathf.Max(1, _consumeShakeVibrato),
                    Mathf.Clamp(_consumeShakeRandomness, 0f, 90f),
                    false,
                    true,
                    ShakeRandomnessMode.Harmonic));
            sequence.Append(
                _shotShakeVisual
                    .DOLocalMove(_shotShakeRestLocalPosition, recoverDuration)
                    .SetEase(Ease.OutBack));
            sequence.OnComplete(() =>
            {
                if (_shotShakeVisual != null)
                    _shotShakeVisual.localPosition = _shotShakeRestLocalPosition;

                if (_shotShakeSequence == sequence)
                    _shotShakeSequence = null;
            });
        }

        private void ResetShotShake()
        {
            if (_shotShakeSequence != null)
            {
                _shotShakeSequence.Kill(false);
                _shotShakeSequence = null;
            }

            if (_shotShakeVisual != null)
                _shotShakeVisual.localPosition = _shotShakeRestLocalPosition;
        }
    }
}
