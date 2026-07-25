using System.Reflection;
using NUnit.Framework;
using PixelFlowClone.Entities;
using UnityEngine;

namespace PixelFlowClone.Tests.EditMode
{
    public class CollectorShotShakeAnimationTests
    {
        private GameObject _collectorObject;

        [TearDown]
        public void TearDown()
        {
            if (_collectorObject != null)
                Object.DestroyImmediate(_collectorObject);
        }

        [Test]
        public void Defaults_ForStrongCollectorRecoil_MatchApprovedFeelBrief()
        {
            Assert.That(
                CollectorShotShakeAnimation.DefaultDurationSeconds,
                Is.EqualTo(0.24f).Within(0.001f));
            Assert.That(
                CollectorShotShakeAnimation.DefaultAmplitude,
                Is.EqualTo(0.1f).Within(0.001f));
            Assert.That(
                CollectorShotShakeAnimation.DefaultOscillations,
                Is.EqualTo(9f).Within(0.001f));
        }

        [Test]
        public void Evaluate_AtFirstAttackPeak_ProducesBackwardRecoilAndLateralShake()
        {
            float duration = CollectorShotShakeAnimation.DefaultDurationSeconds;
            CollectorShotShakeFrame frame = CollectorShotShakeAnimation.Evaluate(
                duration / (4f * CollectorShotShakeAnimation.DefaultOscillations),
                duration,
                CollectorShotShakeAnimation.DefaultAmplitude,
                CollectorShotShakeAnimation.DefaultOscillations);

            Assert.That(frame.IsComplete, Is.False);
            Assert.That(frame.LocalOffset.y, Is.LessThan(0f));
            Assert.That(frame.LocalOffset.x, Is.GreaterThan(0f));
            Assert.That(
                frame.LocalOffset.magnitude,
                Is.LessThanOrEqualTo(CollectorShotShakeAnimation.DefaultAmplitude));
        }

        [Test]
        public void Evaluate_AtLaterMatchingPeak_ReturnsDampedOffset()
        {
            float duration = CollectorShotShakeAnimation.DefaultDurationSeconds;
            CollectorShotShakeFrame earlyFrame = CollectorShotShakeAnimation.Evaluate(
                duration / (4f * CollectorShotShakeAnimation.DefaultOscillations),
                duration,
                CollectorShotShakeAnimation.DefaultAmplitude,
                CollectorShotShakeAnimation.DefaultOscillations);
            CollectorShotShakeFrame lateFrame = CollectorShotShakeAnimation.Evaluate(
                duration * 5f / (4f * CollectorShotShakeAnimation.DefaultOscillations),
                duration,
                CollectorShotShakeAnimation.DefaultAmplitude,
                CollectorShotShakeAnimation.DefaultOscillations);

            Assert.That(
                lateFrame.LocalOffset.magnitude,
                Is.LessThan(earlyFrame.LocalOffset.magnitude));
        }

        [Test]
        public void Evaluate_AfterDuration_RestoresAuthoredPosition()
        {
            CollectorShotShakeFrame frame = CollectorShotShakeAnimation.Evaluate(
                CollectorShotShakeAnimation.DefaultDurationSeconds,
                CollectorShotShakeAnimation.DefaultDurationSeconds,
                CollectorShotShakeAnimation.DefaultAmplitude,
                CollectorShotShakeAnimation.DefaultOscillations);

            Assert.That(frame.IsComplete, Is.True);
            Assert.That(frame.LocalOffset, Is.EqualTo(Vector2.zero));
        }

        [TestCase(0f, 0f, 0f)]
        [TestCase(-1f, -1f, -1f)]
        public void Evaluate_WithNonPositiveTunables_ReturnsFiniteFrame(
            float duration,
            float amplitude,
            float oscillations)
        {
            CollectorShotShakeFrame frame = CollectorShotShakeAnimation.Evaluate(
                0.01f,
                duration,
                amplitude,
                oscillations);

            Assert.That(float.IsNaN(frame.LocalOffset.x), Is.False);
            Assert.That(float.IsNaN(frame.LocalOffset.y), Is.False);
            Assert.That(float.IsInfinity(frame.LocalOffset.x), Is.False);
            Assert.That(float.IsInfinity(frame.LocalOffset.y), Is.False);
        }

        [Test]
        public void Awake_WithRootSpriteRenderer_CreatesDedicatedVisualPivot()
        {
            CollectorUnit collector = CreateCollector();
            Transform capacityLabel = AttachCapacityLabel(collector);
            SpriteRenderer rootRenderer = collector.GetComponent<SpriteRenderer>();
            Transform movementVisual = collector.transform.Find("MovementVisualPivot");
            Transform visual = collector.transform.Find("MovementVisualPivot/ShotShakeVisual");

            Assert.That(movementVisual, Is.Not.Null);
            Assert.That(visual, Is.Not.Null);
            Assert.That(capacityLabel.parent, Is.EqualTo(movementVisual));
            Assert.That(visual.GetComponent<SpriteRenderer>(), Is.Not.Null);
            Assert.That(rootRenderer.enabled, Is.False);
            Assert.That(collector.GetComponent<Rigidbody2D>(), Is.Not.Null);
        }

        [Test]
        public void PlayShotShake_WhenRepeated_RestartsWithoutStackingOffset()
        {
            CollectorUnit collector = CreateCollector();
            Transform visual = collector.transform.Find("MovementVisualPivot/ShotShakeVisual");
            FieldInfo sequenceField = typeof(CollectorUnit).GetField(
                "_shotShakeSequence",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(visual, Is.Not.Null);
            Assert.That(sequenceField, Is.Not.Null);

            collector.PlayShotShake();
            object firstSequence = sequenceField.GetValue(collector);
            visual.localPosition = new Vector3(0.02f, -0.03f, 0f);
            collector.PlayShotShake();
            object restartedSequence = sequenceField.GetValue(collector);

            Assert.That(firstSequence, Is.Not.Null);
            Assert.That(restartedSequence, Is.Not.Null);
            Assert.That(restartedSequence, Is.Not.SameAs(firstSequence));
            Assert.That(visual.localPosition, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void PlayDispatchJumpFrom_StartsVisualAtPreviousWorldPosition()
        {
            CollectorUnit collector = CreateCollector();
            Transform capacityLabel = AttachCapacityLabel(collector);
            Transform movementVisual = collector.transform.Find("MovementVisualPivot");
            Vector3 sourceWorldPosition = collector.transform.position + new Vector3(1.25f, -2f, 0f);
            Vector3 labelOffset = capacityLabel.position - movementVisual.position;

            collector.PlayDispatchJumpFrom(sourceWorldPosition);

            Assert.That(movementVisual, Is.Not.Null);
            Assert.That(movementVisual.position, Is.EqualTo(sourceWorldPosition));
            Assert.That(
                Vector3.Distance(
                    capacityLabel.position,
                    sourceWorldPosition + labelOffset),
                Is.LessThan(0.001f));
        }

        [Test]
        public void OnDisable_WhenInvokedDuringShotShake_RestoresVisualPivot()
        {
            CollectorUnit collector = CreateCollector();
            Transform movementVisual = collector.transform.Find("MovementVisualPivot");
            Transform visual = collector.transform.Find("MovementVisualPivot/ShotShakeVisual");
            MethodInfo onDisable = typeof(CollectorUnit).GetMethod(
                "OnDisable",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(visual, Is.Not.Null);
            Assert.That(onDisable, Is.Not.Null);
            movementVisual.localPosition = new Vector3(0.3f, 0.5f, 0f);
            visual.localPosition = new Vector3(0.02f, -0.03f, 0f);

            onDisable.Invoke(collector, null);

            Assert.That(movementVisual.localPosition, Is.EqualTo(Vector3.zero));
            Assert.That(visual.localPosition, Is.EqualTo(Vector3.zero));
        }

        private CollectorUnit CreateCollector()
        {
            _collectorObject = new GameObject("CollectorShotShakeTest");
            CollectorUnit collector = _collectorObject.AddComponent<CollectorUnit>();
            MethodInfo awake = typeof(CollectorUnit).GetMethod(
                "Awake",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(awake, Is.Not.Null);
            awake.Invoke(collector, null);
            return collector;
        }

        private static Transform AttachCapacityLabel(CollectorUnit collector)
        {
            System.Type textMeshProType = System.Type.GetType(
                "TMPro.TextMeshPro, Unity.TextMeshPro");
            Assert.That(textMeshProType, Is.Not.Null);
            var labelObject = new GameObject(
                "CapacityLabel",
                typeof(RectTransform));
            Component label = labelObject.AddComponent(textMeshProType);
            labelObject.transform.SetParent(collector.transform, false);
            labelObject.GetComponent<RectTransform>().anchoredPosition =
                new Vector2(0f, 0.094f);

            FieldInfo capacityField = typeof(CollectorUnit).GetField(
                "_capacityLabel",
                BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo awake = typeof(CollectorUnit).GetMethod(
                "Awake",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(capacityField, Is.Not.Null);
            Assert.That(awake, Is.Not.Null);
            capacityField.SetValue(collector, label);
            awake.Invoke(collector, null);
            return labelObject.transform;
        }
    }
}
