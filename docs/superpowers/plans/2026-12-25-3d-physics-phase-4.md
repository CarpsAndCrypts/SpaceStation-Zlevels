# 3D physics, Phase 4 (prediction and drop shadows) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A player controlling a 3D body sees it fall, land and stop at once even with lag, and everyone can see how high a raised body is.

**Architecture:** The client keeps using the same `ZLPhysics3DController` as the server, but only around the 3D body it predicts; everything else is drawn from server state. Height is already drawn as a sprite offset by `ZLClientZLevelsPreAnimSystem` and `ZLClientZLevelsPostAnimSystem`; this phase adds a draw order by height, and one overlay that draws a shadow on whatever is under a raised body.

**Tech Stack:** C#, RobustToolbox ECS, vendored BEPUphysics v1, NUnit integration tests.

**Spec:** `docs/superpowers/specs/2026-12-25-3d-physics-design.md`

## Global Constraints

- No edit under `RobustToolbox/`, no edit to CarpFinder, no hand edit under `Physics3D/Bepu/`.
- `_ZL/` folders, `ZL` prefix, `Content.*.ZL.*` namespaces. This phase should need no stock-file edit.
- Nothing new is networked. Shadows and draw order are worked out on the client.
- 1 tile = 1 m; a level is 2.5 m; a level is drawn `ZLevelOffset` (0.7) tiles high.
- `zl.physics3d` is on by default (the owner's choice, 25 December 2026). Off must still leave no work done and nothing in the air.
- `SandboxTest` passes in `DebugOpt` and `Release` at the end of every task that touches `Content.Shared` or `Content.Client`.
- In a batch, a failing test can print `Skipped` with exit code 0: check the passed count.
- After each task, break each new branch on purpose and check that a test fails.
- Branch `zl-3d-physics`; commit there; never push. Do not start a server or client without the owner.

## What was found in the code

- The client predicts only the player's own body, what it steers, and what it pulls (`Content.Client/Physics/Controllers/MoverController.cs`). A pulled body is on a joint, so BEPU leaves it to Box2D. So a loose crate is never predicted, as in stock, and prediction matters for the body the player *is*. Players become 3D bodies in Phase 5; until then a controllable test body stands in.
- The client now loads every awake 3D body it knows of and steps every world on each replayed tick, though it moves none of them.
- Changing level is the server's alone. A predicted body waits just under 0 or over 1 until the server's level change arrives.
- The engine sorts sprites of one draw depth by `RenderOrder`, then by the lowest edge of the sprite on screen. A raised sprite's edge is higher up the screen, so the upper crate of a stack is drawn *behind* the lower one.

## Decisions

1. **The client loads only what a predicted 3D body can meet:** bodies within 5 m of one, on its level and the levels directly above and below. With no predicted 3D body it loads nothing and steps nothing.
2. **Loose crates stay unpredicted**, as in stock. Pushing one feels as it does now.
3. **A raised body's draw order goes by its bottom.** `RenderOrder` is 1 plus the drawn height in centimetres while it is raised, and goes back to 0 when it is down. A value set by something else (drag and drop, hands) is left alone.
4. **Every body drawn off its floor gets a shadow**, mobs that jump or fly included, not only 3D bodies. A body resting on a table or on another body has none, because there is no gap under it.
5. **The shadow falls on the highest thing under the body's middle:** the floor of its level or of one below, a table, or a 3D body. It is a soft round spot as wide as the body's fixture, black, with opacity 0.4 fading to 0.15 at one level of height.
6. **Shadows are drawn at draw depth `BelowMobs`**, over floors, tables and items and under mobs. One that falls on another crate may be partly hidden behind it.
7. **No shadow on a ship in the middle of a climb** (`ZLShuttleClimbComponent`), whose floor is drawn in another place than it is.

## Review Focus

- A lagging player falling a level: no snap back up, no second landing sound, and no damage twice.
- A player walking over a hole whose edge the client has not been sent yet (just out of view): it is corrected by the server and no error is logged.
- A predicted body whose table or crate is removed by someone else: it falls when the news arrives and does not hover.
- A player dying, changing body or going ghost while in the air: the old body carries on from server state, with its draw order and shadow cleaned up.
- 200 raised objects in view at once: the shadow pass stays cheap.

---

### Task 1: The client steps only what it predicts

**Files:**
- Modify: `Content.Shared/_ZL/Physics3D/ZLPhysics3DController.cs`, `ZLPhysics3DSystem.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DPredictionTest.cs` (new)

**Interfaces:**
- Produces: `int ZLPhysics3DSystem.StepCount { get; internal set; }` (worlds stepped since start). The test file has a helper `Start(int lead)` that builds the two-level map of `ZLPhysics3DFallTest`, attaches the player to a `ZLTestBody3D`, and calls `Pair.SyncTicks(lead)`.

- [ ] **Step 1: Write failing tests**
  - `AClientThatPredictsNothingStepsNothing`: player attached to an ordinary mob, 5 crates sliding; over 30 ticks the client's `BodyCount` is 0 and `StepCount` does not change.
  - `AClientLoadsOnlyWhatIsNear`: a predicted body, one crate 3 m away and one 9 m away; `BodyCount` is 2.
  - `ACrateComingNearIsLoaded`: the far crate slides to 2 m; `BodyCount` becomes 3.
- [ ] **Step 2: Run.** `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~ZLPhysics3DPrediction"`. Expected: all three fail (every body is loaded today; the last also checks 2 before the crate arrives).
- [ ] **Step 3: Implement** decision 1 in `UpdateBeforeSolve`, for `prediction` only: collect the predicted 3D bodies first, and skip any other body that is not near one. A world with no `Dynamic` body in it is not stepped, on either side.
- [ ] **Step 4: Run all of `Tests.ZL.Physics3D`.** Expected: pass. **Step 5: Commit** `Step 3D physics on a client only round what it predicts`.

### Task 2: Prediction holds with lag

**Files:**
- Modify: `ZLPhysics3DController.cs`, `ZLBody3DState.cs`, and `Content.Shared/_ZL/Core/Systems/ZLSharedZLevelsSystem.Update.cs` if a test calls for it
- Test: `ZLPhysics3DPredictionTest.cs`

**Interfaces:**
- Consumes: `Start(int lead)`. A lead of 6 ticks is 200 ms.

- [ ] **Step 1: Write the tests.** Each runs with a lead of 1 and of 6, and records the client's position and height every tick.
  - `APredictedBodyStopsAtAWall`, `APredictedBodyLandsOnATable`: client and server end within 0.05 m in X, Y and height, and no recorded tick moves back by more than 0.05 m.
  - `APredictedBodyFallsThroughAHole`: ends on the lower level, within 0.05 m; the drawn world height never rises by more than 0.05 m before the landing bounce; the client raises `ZLZLevelHitEvent` once.
  - `ReplayingATickGivesTheSameResult`: on the client, reset and replay 6 ticks for a body sliding along a wall; the result equals the first run within 0.001 m.
  - `APushedPredictedBodyIsCorrected`: the server gives the body 3 m/s the client could not know of; within 0.05 m, 10 ticks after the state arrives.
  - `RemovingTheTableUnderAPredictedBody`: it falls on the client too, and ends at 0.
  - `LeavingABodyInTheAirCleansUp`: the player is attached to another entity mid-fall; the old body is no longer `OwnsMotion` on the client and lands where the server says.
- [ ] **Step 2: Run and note which fail.** This is a measurement: `ThePredictedClientAgreesWithTheServer` already passes at a lead of 1, so some may pass at once. Break the code on purpose under each one that does, so that it is known to test something.
- [ ] **Step 3: Fix what fails.** First suspects are values kept in `ZLBody3DState` from one tick to the next (`AtRest`, `Supporter`, `Wanted`, `NewContact`, `Resting`): when a client goes back to replay, they are from the tick it had reached. If so, clear them when the replayed tick is not the one after the last tick stepped.
- [ ] **Step 4: Run `Tests.ZL` and `SandboxTest`.** Expected: pass. **Step 5: Commit** `Keep 3D bodies predicted right when the server lags`.

### Task 3: Higher things are drawn in front

**Files:**
- Modify: `Content.Client/_ZL/Core/ZLClientZLevelsSystem.cs`, `ZLZVisualHeightComponent.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Core/ZLZLevelViewTest.cs`

**Interfaces:**
- Produces: `static uint ZLClientZLevelsSystem.HeightOrder(float height)`: 0 for a height of 0 or less, otherwise 1 + the height in centimetres (height x 250), rounded.

- [ ] **Step 1: Write failing tests**
  - `TheUpperOfAStackIsDrawnInFront`: two crates at one place, at 0.01 and 0.4 levels; after a frame the upper one's `RenderOrder` is larger, and both have the draw depth `OverMobs`.
  - `LandingPutsTheOrderBack`: back at 0, `RenderOrder` is 0 and the visual component is gone.
  - `AnOrderSetByAnotherSystemIsKept`: `RenderOrder` 5000 set from outside is still 5000 after the body rises and lands.
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decision 3 in the pre-animation pass. Keep the value last written on `ZLZVisualHeightComponent`, and write only while the sprite still has that value.
- [ ] **Step 4: Run, expect pass. Step 5: Commit** `Draw raised things in front of what is under them`.

### Task 4: Drop shadows

**Files:**
- Create: `Content.Client/_ZL/Core/Overlays/ZLDropShadowOverlay.cs`, `Content.Client/_ZL/Core/ZLDropShadowSystem.cs`, `Resources/Textures/_ZL/Effects/drop_shadow.png` (64x64, white soft disc, with its licence entry)
- Modify: `Content.Shared/_ZL/Physics3D/ZLPhysics3DSystem.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLDropShadowTest.cs`

**Interfaces:**
- Consumes: `ZLStaticGeometrySystem.TryGetSolidHeights` (works without loaded chunks), `ZLZPhysicsComponent.CachedGroundHeight`, `ZLZVisualHeightComponent.VisualPosition`.
- Produces:
  - `bool ZLPhysics3DSystem.TryGetSurfaceBelow(EntityUid uid, out EntityUid map, out float height)`: the map whose floor the surface belongs to, and its height above that floor, in levels. False over open space.
  - `readonly record struct ZLDropShadow(MapId Map, Vector2 Position, float SurfaceHeight, float Radius, float Opacity)`
  - `IReadOnlyList<ZLDropShadow> ZLDropShadowSystem.Shadows`, rebuilt every frame.

- [ ] **Step 1: Write failing tests**
  - `ACrateInTheAirHasAShadowOnItsFloor`; `ACrateOnTheFloorHasNone`; `ACrateOnATableHasNone`.
  - `ACrateOverATableShadowsTheTable`: surface height 0.4.
  - `ACrateOverAHoleShadowsTheLevelBelow`: `Map` is the lower level's, with the crate's own world position.
  - `NothingBelowMeansNoShadow`: over open space.
  - `TheShadowFadesWithHeight`: opacity 0.4 at 0 and 0.15 at one level or more.
  - `AClimbingShipHasNoShadows`.
- [ ] **Step 2: Run, expect failures.**
- [ ] **Step 3: Implement.** The system walks the entities the pre-animation pass gathered, never all bodies; anything less than 0.02 levels above its surface is skipped. The overlay uses `OverlaySpace.WorldSpaceEntities` with `ZOrder` `BelowMobs` and draws the shadows whose map is `args.MapId`, moved up the screen by the surface's height x `ZLevelOffset`, turned against the eye's rotation as the post-animation pass does for sprites. Levels need no other shift: `ZEye` moves each level's camera.
- [ ] **Step 4: Run, expect pass**, with `SandboxTest` in `DebugOpt` and `Release`. **Step 5: Commit** `Draw drop shadows under raised bodies`.

### Task 5: Cost, something to steer, and the check

**Files:**
- Modify: `Resources/Prototypes/_ZL/Entities/physics3d_test.yml`, `ZLPhysics3DCostTest.cs`
- Test: `ZLPhysics3DPredictionTest.cs`

- [ ] **Step 1: Add `ZLPhysics3DTestRunner`**: the test crate with `InputMover`, `MovementSpeedModifier` and an `Eye`, that an admin can take over with the Control Mob verb. Test `TheRunnerCanBeSteered`: with the player attached and "move right" held for 30 ticks, it moves more than 1 m on both sides, and they agree within 0.05 m.
- [ ] **Step 2: Measure the client** in `Release`, `[Explicit]`: a predicted body among 200 crates with a lead of 6 ticks, average and worst client tick, cvar off and on. Target: 3 ms or less added. Also rerun `MeasureOnAStation`, and find out what the single 141 ms tick seen on 25 December 2026 was: run it 5 times and log garbage collections. Report the numbers. If the target is missed, report before optimising further.
- [ ] **Step 3: Run** `Tests.ZL`, `ZLBepuTest`, `SandboxTest` (`Tools`, `DebugOpt`, `Release`) and the YAML linter; commit.
- [ ] **Step 4: Fresh whole-phase review**, one fix pass, then package a server.
- [ ] **Step 5: Owner check.** On a multi-level map: stack two crates and look at which is in front; drop one down a hole and watch its shadow on the level below; take over a `ZLPhysics3DTestRunner` and walk into walls, onto a hole and off a table. Then again with `cvar net.fakelagmin 0.2` in the server console (clients may not set it). Tick the roadmap only after the owner reports.

## Not in this phase

- Players, mobs, ordinary items and shots as 3D bodies; jump, crouch and jetpack keys; thrown arcs (Phase 5).
- Square bodies, so real crates and lockers (suggested for the start of Phase 5).
- Two bodies meeting in the air counting as a floor landing. It has to be fixed before mobs become 3D bodies: first task of Phase 5.
- Shadows cast by walls or by light, and any 3D view (SS12, later).

## Known risks

- A client knows only the tiles and structures it has been sent. At the edge of view a predicted body can briefly pass what it has not received; the server then puts it back.
- BEPU keeps contact history between steps, and a replay starts with a later one. Task 2 measures whether this shows; if it does, contacts of the predicted body are rebuilt before a replay.
- A raised thing is drawn over a mob that stands in front of it, as it already is today. Real depth comes with the 3D view.
