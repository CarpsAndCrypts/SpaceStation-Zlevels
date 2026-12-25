# 3D physics, Phase 3 (floors, walls, falling, shuttles) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A 3D body falls, lands, rests on things and is stopped by walls in BEPU, on stations and on moving shuttles.

**Architecture:** `ZLStaticGeometrySystem` builds one kinematic BEPU compound per 16x16 grid chunk, from tiles and anchored entities, near moving 3D bodies only. `ZLPhysics3DController` integrates height as well as X and Y and writes the result to `ZLZPhysicsComponent`. The existing z-level step then skips its own integration for that body and does the rest as today: landing events, bounce, level change, body status, sleep.

**Tech Stack:** C#, RobustToolbox ECS, vendored BEPUphysics v1, NUnit integration tests.

**Spec:** `docs/superpowers/specs/2026-12-25-3d-physics-design.md`

## Global Constraints

- No edit under `RobustToolbox/`, no edit to CarpFinder, no hand edit under `Physics3D/Bepu/`.
- `_ZL/` folders, `ZL` prefix, `Content.*.ZL.*` namespaces. This phase should need no stock-file edit.
- Colliders are never entities, never networked and never saved.
- 1 tile = 1 m; a level is 2.5 m; world height = (depth + `LocalPosition`) x 2.5. `ZLZPhysicsComponent.Velocity` is in levels per second.
- `zl.physics3d` stays off by default. Off means no collider is built and the old vertical step is unchanged.
- `SandboxTest` passes in `DebugOpt` and `Release` at the end of every task that touches `Content.Shared`.
- In a batch, a failing test can print `Skipped` with exit code 0: check the passed count.
- After each task, break each new branch on purpose and check that a test fails.
- Branch `zl-3d-physics`; commit there; never push. Do not start a server or client without the owner.

## Decisions

1. **The old ground rule stays as a lower limit.** `CachedGroundHeight` holds policy no collider can: undug planet ground, no fall under the lowest level, weightless holes, stairs and ramps. After BEPU steps, a body below it is put back on it. BEPU adds what it does not know: tables, other bodies, wall tops, floor edges, ceilings, sides.
2. **Floor slabs are 0.2 m thick with their top 0.01 m under the level height.** A body whose centre is over a floor is held by the limit in decision 1, so it does not catch on the seams between slab boxes. A slab holds a body that hangs over an edge.
3. **Collider height comes from the collision layer.** `Impassable` or `HighImpassable` in a hard fixture's layer: 2.5 m (walls, windows, doors, grilles). Otherwise 1 m (tables, railings, machines). `ZLCollider3DComponent.Height` overrides it. Anything with `ZLZLevelHighGroundComponent` gets no collider.
4. **Everything on one grid shares its frame.** `PhysicsComponent` velocity is relative to the grid, so chunk velocity is zero and its pose is reloaded each step. BEPU collides a body with a chunk only when they share a grid or a `ZLZGridNetworkComponent`, or the grid is slower than 0.01 m/s. Other pairs are left to Box2D, as now.
5. **A thrown item (`ZLZPhysicsComponent.Disabled`) keeps its height**, as today. Arcs are Phase 5.

## Review Focus

- A floor removed under a resting crate, or the table or crate under it removed: it falls at once, not at the next bump.
- A door closing on or beside a crate: no exception and no launch; the crate ends outside the door or where stock leaves it.
- A crate falling at the 20 levels/s limit: it lands on the floor and never passes through it.
- A grid deleted or split, or a map deleted, while its chunks are loaded: no exception, and the colliders go.
- A crate standing on a table keeps floor friction, because it counts as on the ground, and can be pushed off.

---

### Task 1: Loose ends from Phase 2, before height moves

**Files:**
- Modify: `Content.Shared/_ZL/Physics3D/ZLPhysics3DSystem.cs`, `ZLPhysics3DController.cs`, `ZLBody3DState.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DWorldTest.cs`

**Interfaces:**
- Produces: `ZLBody3DState.Passing` (`HashSet<EntityUid>`: pairs cancelled by height); `HeightBand` is removed.

- [ ] **Step 1: Write failing tests**
  - `PassingOverSomethingRaisesOneHitOnly`: lower a body from `LocalPosition` 0.9 to 0 in steps of 0.02 beside a touching sensor pad at height 0..1 m; `StartCollideEvent` count is 1.
  - `ABodySwitchedOnAtAnotherHeightIsFiltered`: overlapping bodies 2 m apart in height, cvar turned on after contact; `Push` moves one freely past the other.
  - `ChangingMassAndHeightTakesEffect`: set `Mass` to 1000 and `Height` to 2 on a live body; the bounce and the filter follow.
  - `ANonFiniteVelocityIsReset`: set BEPU's velocity to NaN through a test-only internal; the body keeps its last position, has zero velocity, and one error is logged.
- [ ] **Step 2: Run.** `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~ZLPhysics3D"`. Expected: the new tests fail.
- [ ] **Step 3: Implement.** `RegenerateContacts` only when a current contact's heights no longer overlap or an entity in `Passing` now does, then clear `Passing`. Regenerate for every 3D body when the cvar changes. Reapply mass, material and height when they differ. After any call that raises events in `Load`, stop if the body is gone. Ignore hits raised outside the before/after-solve window.
- [ ] **Step 4: Run again.** Expected: pass. **Step 5: Commit** `Tidy 3D height filtering before bodies fall`.

### Task 2: Colliders from tiles and anchored entities

**Files:**
- Create: `Content.Shared/_ZL/Physics3D/ZLStaticGeometrySystem.cs`, `ZLStaticChunk.cs`, `ZLCollider3DComponent.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLStaticGeometryTest.cs`

**Interfaces:**
- Consumes: `ZLPhysics3DSystem.GetWorld(EntityUid map)`.
- Produces:
  - `[RegisterComponent, NetworkedComponent] ZLCollider3DComponent { [DataField] float? Height }`
  - `void ZLStaticGeometrySystem.EnsureNear(EntityUid map, Box2 worldBounds)`: loads chunks of that level and the levels directly above and below.
  - `bool HasCollider(EntityUid uid)`, `bool TryGetHeights(EntityUid uid, out float bottom, out float top)`, `int ChunkCount`, `void Unload()`
  - `event Action<Box2, EntityUid>? Rebuilt` (world bounds, map).
  - `ZLStaticChunk`: `CompoundBody Entity`, `EntityUid Grid`, `Vector2i Index`, `HashSet<EntityUid> Entities`, `bool Dirty`, `TimeSpan LastNear`; per-child collision layer and mask.

- [ ] **Step 1: Write failing tests**
  - `AWallIsFullHeightAndATableIsNot`: `WallSolid` heights 0..2.5, `Table` 0..1.
  - `NothingIsBuiltWithoutABodyNearby`, `AnIdleChunkIsDropped` (10 s after the last body leaves).
  - `ATileChangeRebuildsTheChunk`, `UnanchoringAWallRemovesIt`, `AnOpenDoorHasNoCollider` (`HasCollider` false while `CanCollide` is false).
  - `ADeletedGridDropsItsChunks`, `ASplitGridKeepsItsWalls` (the wall belongs to the new grid's chunk).
  - `CollidersAreNotSaved`: save and load a two-level map holding walls, a table and a test crate; entity count is equal before and after, and the crate keeps its `Mass`.
- [ ] **Step 2: Run, expect failures.**
- [ ] **Step 3: Implement.** Floors: merge each row's non-empty tiles into boxes, then equal rows. Structures: anchored, static, colliding entities with a hard fixture; a box from each fixture's local bounds, turned with the entity, circles as cylinders. Allow for the recentring `CompoundBody` does. Mark dirty from the broadcast events `TileChangedEvent`, `AnchorStateChangedEvent`, `CollisionChangeEvent`, `CollisionLayerChangeEvent`, `PhysicsBodyTypeChangedEvent`; rebuild at most once per step, on next use.
- [ ] **Step 4: Run, expect pass**, with `SandboxTest` in `DebugOpt` and `Release`. **Step 5: Commit** `Build 3D colliders from tiles and structures`.

### Task 3: Walls stop bodies in BEPU

**Files:**
- Modify: `ZLPhysics3DSystem.cs` (collision rule, `OnPreventCollide`, `OnStartCollide`), `ZLPhysics3DController.cs`
- Test: `ZLStaticGeometryTest.cs`

**Interfaces:**
- Consumes: Task 2's API.
- Produces: `bool ZLPhysics3DSystem.HeightsOverlap(EntityUid a, EntityUid b)`, for bodies and structures.

- [ ] **Step 1: Write failing tests**
  - `AWallStopsABodyInBepu`: pushed each tick for 40 ticks, it stops 0.83 to 0.87 m from the wall's centre, and `StartCollideEvent` fired once.
  - `ABodyAboveATablePassesOverIt` (`LocalPosition` 0.6), `ABodyOnTheFloorDoesNot`.
  - `ABouncyBodyComesBackFromAWall`: `Restitution` 1, 5 m/s; it returns at more than 3 m/s. Box2D alone gives 0.
  - `ADoorClosingOnABodyDoesNotLaunchIt`: speed stays under 3 m/s and nothing is logged as an error.
- [ ] **Step 2: Run, expect failures.**
- [ ] **Step 3: Implement.** The rule for body against chunk child: decision 4's frame test, then the layer and mask test already used for bodies; slabs always collide. An anchored entity with a collider no longer counts as an outsider, and its contacts are switched off on the tick of a hit, as for 3D pairs. For a remaining outsider (a player), only X and Y are left to Box2D. Call `EnsureNear` with the body's bounds grown by 2 m plus one step of travel.
- [ ] **Step 4: Run, expect pass**, all Phase 2 tests included. **Step 5: Commit** `Let BEPU collide bodies with walls`.

### Task 4: Falling and landing

**Files:**
- Modify: `ZLPhysics3DController.cs`, `ZLBody3DState.cs`, `ZLPhysics3DSystem.cs`, `Content.Shared/_ZL/Core/Systems/ZLSharedZLevelsSystem.Update.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DFallTest.cs`

**Interfaces:**
- Produces:
  - `float ZLSharedZLevelsSystem.StepVelocity(Entity<ZLZPhysicsComponent> ent, float frameTime)`: gravity plus `ZLGetZVelocityEvent`, moved out of `ProcessZPhysics` and used by both paths.
  - `bool ZLPhysics3DSystem.TryGetVertical(EntityUid uid, out ZLVerticalResult result)`; `readonly record struct ZLVerticalResult(bool Supported, bool HitCeiling, float ImpactVelocity)`, in levels per second. False unless BEPU moved the body this step.

- [ ] **Step 1: Write failing tests**
  - `AFallThroughAHoleMatchesTheOldStep`: one level down, with the cvar off then on. Same count of `ZLZLevelFallMapEvent` and `ZLZLevelHitEvent` (1 each before the first bounce), impact speeds within 0.2, landing ticks within 3.
  - `ABodyLandsOnATableAndSlidesThere`: rests at 1 m (+/- 0.05), `BodyStatus` is `OnGround`, and a push of 2 m/s dies away.
  - `ABodyLandsOnAnotherBody`; `RemovingWhatHoldsItMakesItFall`, for a tile, a table and a crate.
  - `TheFastestFallDoesNotPassAFloor`: `Velocity` -20, floors on both levels; it ends on the upper one.
  - `ABodyThrownUpHitsTheCeiling`: raises `ZLZLevelCeilingHitEvent` and stays on its level.
  - `NothingFallsWithoutGravity`, `NothingFallsUnderTheLowestLevel`, `AStairStillCarriesABody`, `AThrownItemKeepsItsHeight`.
  - `ACrateSlidesSmoothlyAcrossTiles`: over 6 tiles, speed never drops more than friction explains (5 %).
- [ ] **Step 2: Run, expect failures.**
- [ ] **Step 3: Implement.** Bodies use `PositionUpdateMode.Continuous`. Vertical velocity = `StepVelocity` x 2.5, not applied when the z body is asleep or `Disabled`. After the step apply decision 1, then write `LocalPosition` and `Velocity`; where BEPU stopped the body, write the speed it arrived with, so the existing landing code sees the impact. Set `Supported` from BEPU contacts whose normal points up by more than 0.7; `ProcessZPhysics` then takes the distance to ground as 0. Our controller runs before `ZLZPhysicsController`. Wake z bodies inside `Rebuilt` bounds, and those whose supporting body moved or left.
- [ ] **Step 4: Run all of `Tests.ZL` with the cvar off (as they are), and the new tests. Expect pass**, with `SandboxTest` in `DebugOpt` and `Release`. **Step 5: Commit** `Let 3D bodies fall and land in BEPU`.

### Task 5: Shuttles

**Files:**
- Modify: `ZLStaticGeometrySystem.cs`, `ZLPhysics3DSystem.cs`
- Test: `ZLStaticGeometryTest.cs`

- [ ] **Step 1: Write failing tests**
  - `AWallOnAMovingTurningShuttleStopsItsCrate`: grid at 10 m/s and 0.5 rad/s, crate pushed at its wall; it stops at the wall in grid coordinates.
  - `ACrateFallsBetweenDecksOfAMovingShip`: a two-deck grid network at 10 m/s with a hole; the crate lands on the lower deck within 0.2 m of the hole's centre.
  - `AShuttlePassingALooseCrateDoesNotUseBepuForIt`: a crate parented to the map, hit by a moving grid, behaves as with the cvar off (position within 0.2 m).
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decision 4: reload the pose of each loaded chunk on a moving grid at the start of the step. **Step 4: Run, expect pass. Step 5: Commit** `Carry 3D colliders with shuttles`.

### Task 6: Cost, and something to try

**Files:**
- Modify: `ZLPhysics3DController.cs`, `Resources/Prototypes/_ZL/Entities/physics3d_test.yml`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DCostTest.cs`

- [ ] **Step 1: Write a failing test** `RestingBodiesAreNotReloaded`: 200 crates at rest; an internal counter of `Load` calls stays at 0 over 30 ticks, and a crate thrown at one still moves it.
- [ ] **Step 2: Implement.** A body asleep in both Box2D and z physics stays in its world as kinematic and is skipped until it wakes, moves or changes level.
- [ ] **Step 3: Measure** in `Release`, as an `[Explicit]` test on a stock station map: 200 resting and 20 moving crates, average and worst time per tick with the cvar on and off. Target: 5 ms a tick or less added. Report the numbers. If it misses, report before optimising further.
- [ ] **Step 4:** Add `ZLPhysics3DTestBall`: the test crate with `restitution: 0.8` and `ZLZPhysics.bounciness: 0.8`.
- [ ] **Step 5: Run** `Tests.ZL`, `ZLBepuTest`, `SandboxTest` (`Tools`, `DebugOpt`, `Release`) and the YAML linter; commit.
- [ ] **Step 6: Run `UninitializedSaveTest` on `origin/master`** in a separate worktree, to settle whether its failure is older than this branch. Record the answer in the roadmap.
- [ ] **Step 7: Fresh whole-phase review**, one fix pass, then package a server.
- [ ] **Step 8: Owner check.** On a multi-level map with `zl.physics3d true`: throw a crate and a ball at a wall, push one down a hole, remove the floor and a table from under one, close a door beside one, and fly a shuttle with one aboard. Tick the roadmap only after the owner reports.

## Not in this phase

- Players, mobs, ordinary items and shots as 3D bodies, thrown arcs, jump and crouch (Phase 5).
- Square bodies, so real crates and lockers. They need turning in BEPU; to be placed before stock structures are switched over.
- Drop shadows and smoothing (Phase 4).

## Known risks

- An upright body does not tip, so one hanging over an edge stays until it is fully past it.
- `PreventCollideEvent` exceptions from stock code are not seen by BEPU for walls, only layers and masks are. No test object has such an exception; mobs will (Phase 5).
- Decisions 1 and 2 leave most floor contact to the old ground rule. If sliding on slabs proves smooth, the 0.01 m can go.
