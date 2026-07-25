# Game Feel Document

## Feedback Matrix

| Event | Emotion | Visual | Audio | Kinesthetic | Camera | Haptics | Hitstop / Time Scale | Timing | Assets |
|---|---|---|---|---|---|---|---|---|---|
| Tutorial collector tap prompt | Clear, inviting, easy to follow | Translucent white circle expands and fades behind the fingertip at the tracked collector | Existing tap SFX plays when the player taps | Finger moves down and compresses in sync with the circle | None | None | None; use unscaled time | 1.5 s looping cycle; visible only during `TapWaiting` and `TapQueue` | Procedural uGUI circle; no external asset |
| Collector successful shot | Playful, responsive, forceful | Existing pooled white projectile and block hit punch | Existing Consume SFX | Pig visual recoils opposite the shot direction, shakes strongly, then recovers; gameplay root and capacity label stay stable | None | None | None | 0.24 s DOTween sequence; 0.1 world-unit shake; 9 vibrato; repeated shots restart rather than stack | DOTween + existing local systems |
| Collector dispatched from Waiting/Queue | Eager, readable, physical | Pig and capacity label travel together in a world-up arc to the conveyor entry | Existing tap SFX | Takeoff squash followed by an OutBack recovery; pig holds its front-facing queue pose until landing | None | None | None | 0.46 s; conveyor movement and consume stay locked until landing | DOTween + existing collector visual pivots |
| Collector returns to Queue after lap | Satisfying, orderly | Pig and capacity label jump together from the lap endpoint into the assigned queue slot | Existing queue feedback | Pig smoothly rotates from its conveyor facing back to the front-facing queue pose during the arc | None | None | None | 0.46 s; queue ownership changes immediately, visual settles at the assigned slot | DOTween + existing collector visual pivots |

## Tuning Notes

- The tap pulse and finger press share one normalized phase so their attack and release stay synchronized.
- The circle is created once during UI initialization and reused; no per-frame allocation or particle spawning.
- Rule of Three is satisfied by the pulse visual, existing tap audio, and finger compression/movement.
- Collector shot feedback shares one trigger across the projectile, Consume SFX, and pig recoil.
- Shot recoil animates only `ShotShakeVisual`; dispatch/queue jumps animate `MovementVisualPivot`, which contains both the pig and capacity label.
- Conveyor movement starts only after the dispatch jump lands. Before landing, the pig keeps the authored front pose used by Waiting and Queue.
- End-lap queue transfer preserves the conveyor-facing pose at takeoff and blends it back to the front pose by landing.
- Repeated shots restart the 0.24-second envelope; disable and pool reset kill active tweens and restore the authored visual pose.
