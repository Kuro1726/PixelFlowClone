using NUnit.Framework;
using PixelFlowClone.Data;
using PixelFlowClone.Entities;
using PixelFlowClone.Managers;
using PixelFlowClone.Utils;
using UnityEngine;

namespace PixelFlowClone.Tests.EditMode
{
    public class QueueStateTests
    {
        [Test]
        public void EnqueueFails_WhenAllSlotsOccupied()
        {
            bool canEnqueue = QueueStateLogic.CanEnqueueFromLap(
                CollectorState.OnConveyor,
                capacity: 5,
                occupiedSlots: 5,
                maxSlots: 5);

            Assert.That(canEnqueue, Is.False);
        }

        [Test]
        public void DispatchFromQueueFails_WhenConveyorFull()
        {
            bool canDispatch = QueueStateLogic.CanDispatchFromQueue(
                CollectorState.InQueueSlot,
                isInQueueSlot: true,
                conveyorActive: 5,
                conveyorMax: 5);

            Assert.That(canDispatch, Is.False);
        }

        [Test]
        public void EnqueueSucceeds_WhenQueueHasEmptySlot()
        {
            bool canEnqueue = QueueStateLogic.CanEnqueueFromLap(
                CollectorState.OnConveyor,
                capacity: 3,
                occupiedSlots: 4,
                maxSlots: 5);

            Assert.That(canEnqueue, Is.True);
        }

        [Test]
        public void DispatchFromQueueSucceeds_WhenConveyorHasSpace()
        {
            bool canDispatch = QueueStateLogic.CanDispatchFromQueue(
                CollectorState.InQueueSlot,
                isInQueueSlot: true,
                conveyorActive: 4,
                conveyorMax: 5);

            Assert.That(canDispatch, Is.True);
        }

        [Test]
        public void DispatchFromWaiting_Succeeds_WhenConveyorHasSpace()
        {
            bool canDispatch = QueueStateLogic.CanDispatchFromWaiting(
                CollectorState.InWaitingStack,
                isWaitingFront: true,
                conveyorActive: 2,
                conveyorMax: 5);

            Assert.That(canDispatch, Is.True);
        }

        [Test]
        public void DispatchFromWaiting_Fails_WhenConveyorFull()
        {
            bool canDispatch = QueueStateLogic.CanDispatchFromWaiting(
                CollectorState.InWaitingStack,
                isWaitingFront: true,
                conveyorActive: 5,
                conveyorMax: 5);

            Assert.That(canDispatch, Is.False);
        }

        [TestCase(2, 1, true)]
        [TestCase(2, 2, false)]
        public void EndgameRush_CountsWaitingAndQueuedCollectors(
            int waiting,
            int queued,
            bool expected)
        {
            var conveyorObject = new GameObject("Conveyor");
            var config = ScriptableObject.CreateInstance<GameConfigSO>();
            try
            {
                config.EndgameCollectorThreshold = 3;
                ConveyorPathManager conveyor = conveyorObject.AddComponent<ConveyorPathManager>();
                conveyor.Configure(conveyorObject.transform, null, config);
                conveyor.Configure(new FakeQueue(waiting, queued), null);

                Assert.That(conveyor.CountAliveCollectors(), Is.EqualTo(waiting + queued));
                Assert.That(conveyor.IsEndgameRushActive(), Is.EqualTo(expected));
            }
            finally
            {
                Object.DestroyImmediate(conveyorObject);
                Object.DestroyImmediate(config);
            }
        }

        private sealed class FakeQueue : ICollectorQueueFlow
        {
            public FakeQueue(int waiting, int occupied)
            {
                WaitingCount = waiting;
                OccupiedSlots = occupied;
            }

            public int OccupiedSlots { get; }
            public int MaxSlots => 5;
            public int WaitingCount { get; }
        }
    }
}
