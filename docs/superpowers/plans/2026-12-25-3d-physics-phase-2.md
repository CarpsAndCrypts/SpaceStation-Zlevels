# 3D physics, Phase 2 (hit-event experiment, then the bridge) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Prove that BEPU can own the motion of chosen entities while Box2D keeps reporting hits, then build the components and one world per stack on it.

**Architecture:** A `VirtualController` reads each 3D body's wanted velocity before Box2D's step, and after it overwrites Box2D's result with BEPU's. Box2D stays for fixtures, lookups and hit events. Only entities carrying `ZLPhysicsBody3DComponent` are affected, and no stock prototype gets it in this phase.

**Tech Stack:** C# 14, RobustToolbox v299.2.1, vendored BEPU in `Content.Shared.ZL.Physics3D.Bepu`, NUnit integration tests.

**Spec:** `docs/superpowers/specs/2026-12-25-3d-physics-design.md`

## Global Constraints

- No edits under `RobustToolbox/`. No changes to CarpFinder.
- `_ZL/` folders, `ZL` prefix, `Content.*.ZL.*` namespaces. No stock-file edits without a `// SpaceStation-Zlevels:` mark and a row in `.agents/upstream-touchpoints.md`.
- Everything is inactive unless `zl.physics3d` is on.
- 1 tile = 1 m; a level is 2.5 m; world height = (depth + local height) × 2.5.
- BEPU's static settings are shared by server and client in one process: set them once in a static constructor, never per world.
- `SandboxTest` must pass in `DebugOpt` and `Release` at the end of every task that touches `Content.Shared`.
- Build and test on branch `zl-3d-physics`. Ask the owner before starting a server or client.

## Rulings in this plan

- **Height stays with the old z-physics until Phase 3.** BEPU has no floors yet, so it runs without gravity and takes height from `ZLZPhysicsComponent.LocalPosition`. Phase 2 gives BEPU horizontal motion, body-to-body collision and height filtering.
- **Against anything that is not a 3D body, Box2D's result stands** for that tick. Walls are not in BEPU until Phase 3, and test entities must not pass through them.

## Review Focus

- A 3D body deleted, or its map deleted, from inside its own hit handler: no exception, and it leaves the BEPU world.
- A 3D body picked up, put in a container or buckled: it leaves the world and returns when loose, without a velocity spike.
- A teleport (admin, stairs, ladder): BEPU takes the new position and does not drag the body back.
- A paused map: nothing on it moves.
- `zl.physics3d` turned off mid-round: bodies carry on under Box2D with sane velocities.

---

## Part A: the experiment

### Task 1: The six questions as tests

**Files:**
- Create: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DBridgeTest.cs` (test prototypes and a test-only hit handler component included)
- Create: `Content.Shared/_ZL/Physics3D/ZLPhysicsBody3DComponent.cs`

**Interfaces:**
- Produces: `[RegisterComponent, NetworkedComponent] ZLPhysicsBody3DComponent` with `float Mass = 10f`, `float Radius = 0.35f`, `float Height = 1f` (metres), `float Restitution = 0f`, `float Friction = 0.5f`, all `[DataField, AutoNetworkedField]`.
- Test prototypes: `ZLTestBody3D` (dynamic, hard circle fixture radius 0.35, `ZLPhysicsBody3D`, `ZLZPhysics`) and variants adding the stock components each test needs. Every test turns `zl.physics3d` on and restores it.

- [ ] **Step 1: Write the six tests.**

| Test | Setup | Assert |
|---|---|---|
| `AThrownItemAndAShotStillHit` | throw a 3D item, and fire a stock projectile, at a 3D body with `Damageable` | thrown item loses `ThrownItemComponent` on contact; body's damage > 0 |
| `AHeightChangeChangesWhatCollides` | two bodies on a collision course, one at `LocalPosition` 0.8 | they pass through, no `StartCollideEvent`; after setting it to 0 they collide |
| `APushedBodyRestsWithoutJitter` | a body held against another for 90 ticks | over the last 30 ticks each position varies < 0.01 m |
| `ThePredictedClientAgreesWithTheServer` | a player-controlled 3D body walks into another for 60 ticks | client and server positions differ < 0.1 m at the end |
| `AHitHandlersVelocityChangeSurvives` | test handler sets velocity (0, 5) on hit | 3 ticks later velocity.Y > 3 |
| `HighSpeedImpactStillDamages` | body with `DamageOnHighSpeedImpact` (minimumSpeed 5) thrown at 10 m/s into a 3D body | it takes damage |

- [ ] **Step 2: Run them with the cvar left off** (temporarily): `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~ZLPhysics3DBridgeTest"`. Expected: all but `AHeightChangeChangesWhatCollides` pass under plain Box2D. A test that fails here is wrong; fix it before going on.
- [ ] **Step 3: Turn the cvar back on. Commit** `Add the hit-event experiment tests`.

Tests that pass before there is a bridge prove nothing yet; Task 2 Step 1 makes them able to fail.

### Task 2: The smallest bridge

**Files:**
- Create: `Content.Shared/_ZL/Physics3D/ZLPhysics3DController.cs`
- Modify: `Content.Shared/_ZL/Physics3D/ZLPhysics3DSystem.cs`

**Interfaces:**
- Consumes: `ZLPhysicsBody3DComponent`, `ZLPhysics3DSystem.World`.
- Produces: `public sealed partial class ZLPhysics3DController : VirtualController`, `UpdatesAfter` `SharedMoverController` and `TileFrictionController`.

- [ ] **Step 1: Write the controller so BEPU owns motion**, and add to each test an assertion that the body is in `World` (so none can pass on Box2D alone). Per tick:
  - `UpdateBeforeSolve`: record the body's velocity as wanted; load position and velocity into an upright BEPU cylinder with rotation locked (zero inverse inertia). BEPU radius = fixture radius − 0.02 m, so bodies BEPU holds together still overlap for Box2D.
  - `UpdateAfterSolve`: step BEPU once (`TimeStepDuration = frameTime`), then write its XY with `SharedTransformSystem` and its velocity with `SetLinearVelocity`.
  - On a predicting client, predicted bodies are dynamic in BEPU and all others kinematic.
- [ ] **Step 2: Run the tests.** Expected: the two handler tests and probably the impact test fail.
- [ ] **Step 3: Keep hit handlers' velocity changes.** First candidate: handler change = velocity after the solve − wanted velocity − the solver's own impulses (read from `Contact.Manifold` point impulses × inverse mass, over `PhysicsComponent` contacts via `SharedPhysicsSystem.GetContacts`; allow for damping). Add it to what BEPU applies.
- [ ] **Step 4: Give handlers the approach speed.** When BEPU reports a new contact, put the pre-impact velocity on `PhysicsComponent` at the next `UpdateBeforeSolve`, which runs before Box2D raises `StartCollideEvent`.
- [ ] **Step 5: Height filtering.** `ZLPhysics3DSystem` handles `PreventCollideEvent` for `ZLPhysicsBody3DComponent`, cancelling when the height ranges do not overlap, and calls `SharedBroadphaseSystem.RegenerateContacts` when a body's height moves by 0.1 m or more.
- [ ] **Step 6: Leave Box2D's result** for a body that is touching a hard entity without `ZLPhysicsBody3DComponent`.
- [ ] **Step 7: Run** the bridge tests, `ZLPhysics3DSystemTest` and `SandboxTest` in `Tools`, `DebugOpt` and `Release`. Expected: all pass, three runs in a row.
- [ ] **Step 8: Commit** `Let BEPU own the motion of 3D bodies`.

### Gate: stop and report

Report to the owner what passed, how, and anything fragile. **Do not start Part B without their go-ahead.** If a test cannot be made to pass without editing stock hit handlers or the engine, stop there; the options are our own collision event plus edits to about 45 handlers, or returning to approach A (Box2D keeps flat movement).

---

## Part B: on top of a passing experiment

### Task 3: One world per stack

**Files:**
- Modify: `ZLPhysics3DSystem.cs`, `ZLPhysics3DController.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DWorldTest.cs`

**Interfaces:**
- Produces: `Space GetWorld(EntityUid map)` replacing `World`: keyed by the z-network entity for maps in a stack, else by the map. Worlds are dropped when their key terminates.

- [ ] **Step 1: Write tests:** `LevelsOfOneStackShareAWorld`, `SeparateMapsDoNot`, `ABodyThatChangesLevelStaysInItsWorld` (world height rises by 2.5), `ADeletedMapDropsItsWorld`, plus one test per Review Focus line.
- [ ] **Step 2: Run, expect failures.** **Step 3: Implement.** **Step 4: Run all `Tests.ZL` and `SandboxTest`; expect pass.**
- [ ] **Step 5: Commit** `Keep one 3D world per z-level stack`.

### Task 4: The 3D transform

**Files:**
- Create: `Content.Shared/_ZL/Physics3D/ZLTransform3DComponent.cs`
- Modify: `ZLPhysics3DSystem.cs`
- Test: `ZLPhysics3DWorldTest.cs`

**Interfaces:**
- Produces: `ZLTransform3DComponent` with `[AutoNetworkedField] Quaternion Rotation` (`System.Numerics`), `[DataField] Vector3 Scale = Vector3.One`; `Vector3 ZLPhysics3DSystem.GetPosition(EntityUid uid)` = (world X, world Y, (depth + local height) × 2.5). Position is computed, never stored or sent.

- [ ] **Step 1: Test** `PositionReadsTheLevelAndHeight`: depth 1, local height 0.5 → Z = 3.75; X and Y equal the transform's. **Step 2: Run, expect failure. Step 3: Implement. Step 4: Pass, with `SandboxTest`. Step 5: Commit.**

### Task 5: Leftovers and something to try

**Files:**
- Modify: `Content.Tests/Shared/_ZL/Physics3D/ZLBepuTest.cs`, `Tools/_ZL/vendor_bepu.py`, `README.md`
- Create: `Resources/Prototypes/_ZL/Entities/physics3d_test.yml`

- [ ] **Step 1:** Extend the two-thread test with a box resting on a `StaticMesh` (exercises the shared pools).
- [ ] **Step 2:** The vendor script refuses a checkout where `git status --porcelain` prints anything, and ignores only a missing destination when clearing it.
- [ ] **Step 3:** In `README.md`, move the BEPU line after "All code … MIT" and start it "Except BEPUphysics".
- [ ] **Step 4:** Add a spawnable `ZLPhysics3DTestCrate` (and only that) carrying `ZLPhysicsBody3D`.
- [ ] **Step 5:** Run all `Tests.ZL`, `ZLBepuTest`, `SandboxTest` (`DebugOpt`, `Release`); commit.
- [ ] **Step 6: Owner check.** With `zl.physics3d true` in the server console, spawn the crate, push and throw it, and walk into it. Tick the roadmap line only after the owner reports.
