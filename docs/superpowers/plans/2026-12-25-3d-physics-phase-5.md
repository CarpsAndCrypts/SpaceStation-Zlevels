# 3D physics, Phase 5 (people, jumping, throws and shots) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Players, animals, items and crates are 3D bodies: they can jump over a railing, stand on a table, throw in an arc, shoot over a crate from a table and steer a jetpack up and down.

**Architecture:** The controller and the bridge of Phases 2 to 4 stay as they are. They learn the shapes real things have, and the component goes on the stock base prototypes. Jump, jetpack and thrown arcs set vertical speed through the z-levels' own `SetZVelocity` and `ZLGetZVelocityEvent`, so prediction, landing and fall damage need nothing new. The phase has two halves, with a server for the owner to try after the first.

**Tech Stack:** C#, RobustToolbox ECS, vendored BEPUphysics v1, NUnit integration tests.

**Spec:** `docs/superpowers/specs/2026-12-25-3d-physics-design.md`

## Global Constraints

- No edit under `RobustToolbox/`, no edit to CarpFinder, no hand edit under `Physics3D/Bepu/`.
- `_ZL/` folders, `ZL` prefix, `Content.*.ZL.*` namespaces. A stock-file edit is marked `// SpaceStation-Zlevels:` (`#` in YAML) and gets its row in `.agents/upstream-touchpoints.md` in the same task. Never commit `.agents/` or `.superpowers/`.
- 1 tile = 1 m; a level is 2.5 m. Heights and vertical speeds on `ZLZPhysicsComponent` are in levels. Vertical gravity is 9.8 levels/s².
- With `zl.physics3d` off, everything moves as before this phase, and Jump does nothing.
- Lasers, melee and clicking ignore height (the owner's choice).
- `SandboxTest` passes in `DebugOpt` and `Release` at the end of every task that touches `Content.Shared` or `Content.Client`.
- In a batch, a failing test can print `Skipped` with exit code 0: check the passed count.
- After each task, break each new branch on purpose and check that a test fails.
- BEPU takes at most 5 ms of a server tick with 10 players on a station.
- Branch `zl-3d-physics`; commit there; never push. Do not start a server or client without the owner.

## What was found in the code

- Only the three test prototypes have `ZLPhysicsBody3D`. Everything in the game is still moved by Box2D.
- A 3D body must be a circle today. Items, crates and lockers are boxes, and some are polygons. `ZLStaticGeometrySystem.Extrude` already turns all of these into BEPU shapes for anchored things.
- **A person of real height cannot stand on a table.** 1.75 m on a 1 m table does not fit under a 2.5 m ceiling. See decision 2.
- A puller has a joint as well as what is pulled, and a body on a joint is left to Box2D. So a player who stood on a table and pulled something would drop into the table.
- Climbing onto a table (verb or drag) switches the climber's table collision off and leaves the climber at floor height.
- Crawling already switches table collision off (`StandingStateSystem.ChangeLayers`), and BEPU goes by the same bits. The spec's Crouch is therefore the crawl key players have (`C`), with a lower body.
- In the air with gravity the stock mover gives no control and takes no speed, so a jump carries on the way it started.
- `ZLZLevelThrowingSystem` and `ZLZLevelProjectileSystem` switch vertical physics off for thrown items and shots, so both fly level.
- A dummy player session gets a full view worked out for it but nothing is sent, so ten players can be measured in a test for time, and for bytes by adding up component states.

## Decisions

1. **What becomes a 3D body:** `BaseSpeciesMobNoCrawl`, `BaseSimpleMob`, `BaseBorgChassis`, `BaseItem`, `BaseStructureDynamic` and `SeatBase`. Not ghosts, jaunts, revenants and the like, which are other children of `BaseMob`. Without the component Box2D moves them, as now.
2. **Bodies are lower than they look**, so that people can stand on tables under a ceiling: people and borgs 1.2 m, simple mobs 0.8 m, anyone lying down 0.5 m, items 0.2 m, crates and other loose structures 1 m, closets and lockers 2 m, seats 0.8 m.
3. **Mass comes from `PhysicsComponent`** unless a prototype sets it. `ZLPhysicsBody3DComponent` is no longer networked: both sides have it from the prototype, so a station's thousands of items cost nothing to send.
4. **3D bodies stay upright.** They turn on the spot as they do now; nothing tumbles. BEPU's `CharacterController` is not used, against the spec: the stock mover decides how people walk, and steps are the z-levels' stairs.
5. **Items ignore tables and people do not block each other**, because BEPU goes by the stock collision bits. An item put on a table lies there as it does today.
6. **Jump:** key `Space`, rebindable. The feet rise 0.5 levels (1.25 m), which clears a 1 m table or railing at a run and cannot reach the next level from the floor. 0.5 s between jumps, no stamina. Not while lying down, pulled, buckled, weightless, or unable to move.
7. **Climbing onto something puts a 3D body on top of it**, at its real height, with its collision left on.
8. **A throw is a low arc** from hand height (1 m) that lands where and when stock would land it. Its top is at most 0.3 levels above the hand, so it does not hit the ceiling.
9. **Shots are not BEPU bodies**, against the spec. A bullet needs no bounce, stock already sweeps it, and hundreds may fly at once. They get a height: they leave at 0.6 m above the shooter's feet, which meets a 0.8 m animal and passes over somebody lying down. They fly level, and tilt towards the middle of a target that was clicked. They pass over what is lower and never leave their level.
10. **Jetpack:** `Space` held goes up, `N` held goes down, both rebindable, only while a jetpack is on. 1 level/s at most. Letting go stops the climb. Where stock refuses a jetpack (a grid with gravity) it stays refused.

## Review Focus

- A player who jumps, dies, is stunned, is buckled, gets put in a locker or goes through a door in mid-air: no stuck height, no body left in the BEPU world.
- Stock step triggers (soap, lava, mousetraps) ignore bodies in the air: jumping over them works, and landing on one triggers it.
- Doors: one that opens lets a mob through at once, and one that closes on a mob does what stock does.
- A vehicle, a pulled chain, or a mob dragging a body over a hole or down a stair: nobody drops into a table or loses the pull for good.
- An older saved map, and `UninitializedSaveTest`: no new kinds of problems beyond the ones known on `origin/master`.

---

## First half: people and things

### Task 1: Two bodies meeting in the air have not landed

**Files:**
- Modify: `Content.Shared/_ZL/Physics3D/ZLPhysics3DController.cs`, `ZLBody3DState.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DFallTest.cs`

**Interfaces:**
- Produces: `bool ZLBody3DState.Carried`: it rests on a floor, on something anchored, or on a body that is itself `Carried` or at rest.

- [ ] **Step 1: Write failing tests**
  - `MeetingInTheAirIsNotALanding`: a crate falling at 6 levels/s catches one falling at 1. Until either reaches the floor, neither gets `ZLZLevelHitEvent` or `ZLZLevelCeilingHitEvent`. Each then gets exactly one landing.
  - `AFallingStackLandsOnce`: two touching crates fall together. Both end at rest, the upper at 0.4, with one landing each.
- [ ] **Step 2: Run, expect failures.** `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~ZLPhysics3DFall"`.
- [ ] **Step 3: Implement.** `supported` and `hitCeiling` in `Rebound` count a 3D body only if it is `Carried`. Otherwise BEPU's own vertical speed stands. Work it out from the lowest body up, within one step, so a stack settles in one tick.
- [ ] **Step 4: Run all of `Tests.ZL.Physics3D`,** expect pass. **Step 5: Commit** `Do not count bodies meeting in the air as landings`.

### Task 2: Square and other shapes

**Files:**
- Create: `Content.Shared/_ZL/Physics3D/ZLShapes3D.cs`
- Modify: `ZLPhysics3DController.cs`, `ZLBody3DState.cs`, `ZLStaticGeometrySystem.cs`, `Resources/Prototypes/_ZL/Entities/physics3d_test.yml`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLShapes3DTest.cs`

**Interfaces:**
- Produces:
  - `static (ConvexShape Shape, Vector3 Centre, Quaternion Turn) ZLShapes3D.Extrude(IPhysShape flat, float height, float shrink = 0f)`, moved from `ZLStaticGeometrySystem`
  - `ZLBody3DState.Entity` is BEPU's `Entity`, not `Cylinder`; `ZLBody3DState.Centre` is the middle of the shape on the body, before it is turned
  - prototype `ZLPhysics3DTestBox` (0.9 x 0.9, 1 m high)

- [ ] **Step 1: Write failing tests**
  - `ABoxStopsAtAWallByItsSide`: its middle ends 0.45 m from the wall, within 0.03, and at 0.636 m when turned by 45 degrees.
  - `ATurnedBoxIsReadAgain`: turning a box at rest wakes it, and a crate slid at it stops at the new side.
  - `AnOffCentreShapeCollidesWhereItIs`; `APolygonIsTaken`.
  - `SeveralHardFixturesCountAsTheirBounds`: a body with two hard fixtures is taken with the box round both.
  - `ABoxStacksOnABox`; `ABoxDoesNotTumble`: hit off its middle, it keeps its rotation and Box2D's spin.
- [ ] **Step 2: Run, expect failures** (no box is simulated today). **Step 3: Implement.** The yaw is read from the transform at each load and is part of what `StaysAtRest` compares. The shape is built again only when the fixtures or the height change. The 0.02 m shrink applies to every shape.
- [ ] **Step 4: Run, expect pass,** with `SandboxTest` in all three builds. **Step 5: Commit** `Take square bodies into 3D physics`.

### Task 3: Items, crates and seats

**Files:**
- Modify: `ZLPhysicsBody3DComponent.cs`, `ZLPhysics3DSystem.cs`, `ZLPhysics3DController.cs`
- Modify (stock, marked): `Entities/Objects/base_item.yml`, `Entities/Structures/base_structure.yml`, `Entities/Structures/Furniture/chairs.yml`, `Entities/Structures/Storage/Closets/base_structureclosets.yml`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLRealBodiesTest.cs`

**Interfaces:**
- Produces: `float? ZLPhysicsBody3DComponent.Mass` (null: from `PhysicsComponent`); `float ZLPhysics3DSystem.HeightOf(Entity<ZLPhysicsBody3DComponent> ent)`, which every reader of `Height` now uses.

- [ ] **Step 1: Write failing tests**
  - `ACrateFallsAndLands` with `CrateGeneric`; `ALockerIsTwoMetresHigh` with `LockerBase`'s first concrete child.
  - `ARestingItemIsNotSimulated`: a dropped item at rest is in no BEPU world. Once pushed it is, and later it is out again.
  - `AnItemPutOnATableStaysAtFloorHeight`, as today.
  - `TheComponentIsNotSent`: `ZLStateSize.Measure` of an item lists no `ZLPhysicsBody3D`.
  - `ItMovesAsFarAsBefore(crate, item, chair)`: pushed at 4 m/s on plating, the distance slid is the same with `zl.physics3d` off and on, within 0.1 m.
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decisions 1 to 3 for these prototypes.
- [ ] **Step 4: Run all of `Tests.ZL`, and the stock tests with `Throw`, `Pull`, `Storage`, `Construction` and `Crate` in their names.** A stock test that fails with the cvar on and passes with it off is a finding to fix here. **Step 5: Commit** `Make items, crates and seats 3D bodies`.

### Task 4: People and animals

**Files:**
- Modify: `ZLPhysics3DController.cs`, `ZLPhysics3DSystem.cs`
- Create: `Content.Shared/_ZL/Climbing/ZLClimb3DSystem.cs`
- Modify (stock, marked): `Body/species_base.yml`, `Entities/Mobs/NPCs/simplemob.yml`, `Entities/Mobs/Cyborgs/base_borg_chassis.yml`; `Content.Shared/Climbing/Systems/ClimbSystem.cs` only if decision 7 cannot be done from its events
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPeople3DTest.cs`

**Interfaces:**
- Consumes: `HeightOf`, `TryGetSolidHeights`, `StartClimbEvent(EntityUid Climbable)`.
- Produces: `HeightOf` gives 0.5 for a body whose `StandingStateComponent` is down.

- [ ] **Step 1: Write failing tests**, with `MobHuman`, each on the server and on a predicting client with a lead of 6 ticks where it moves by input
  - `WalkingIsAsFastAsBefore`: 60 ticks of walking and of sprinting, cvar off and on, within 0.1 m.
  - `AWallStopsAPersonAndTheySlideAlongIt`; `ADoorLetsAPersonThrough`.
  - `CrawlingPassesUnderATable`, and standing up under it stays refused.
  - `AFallHurtsAsBefore`: the same damage and knockdown for one level, cvar off and on.
  - `ClimbingATablePutsYouOnIt`: height 0.4 and at rest; walking off it ends at 0 without damage.
  - `APersonOnATableCanPull`: they stay at 0.4 while pulling a crate on the floor, and the crate follows within 2 m.
  - `PullingDownAStairKeepsThePull`; `BucklingTakesThemOutAndBack`; `AGhostIsNoBody`.
- [ ] **Step 2: Run, expect failures. Step 3: Implement.** A puller is taken in spite of its joint; what is pulled still is not. While a puller touches something, the joint's change to its speed is kept on top of `Wanted`. If the pull test cannot be met that way, a puller goes back to Box2D and keeps the height it stood at; ledger which it was.
- [ ] **Step 4: Run `Tests.ZL` and the stock tests with `Mob`, `Movement`, `Buckle`, `Climb`, `Slip`, `Stun`, `Door` and `Interaction` in their names,** cvar on. Same rule as in Task 3. **Step 5: Commit** `Make people and animals 3D bodies`.

### Task 5: Jumping, and the first server to try

**Files:**
- Create: `Content.Shared/_ZL/Movement/ZLJumperComponent.cs`, `ZLJumpSystem.cs`; `Resources/Locale/en-US/_ZL/input.ftl`
- Modify (stock, marked): `Content.Shared/Input/ContentKeyFunctions.cs`, `Content.Client/Input/ContentContexts.cs`, `Content.Client/Options/UI/Tabs/KeyRebindTab.xaml.cs`, `Resources/keybinds.yml`, and the three mob bases of Task 4
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLJumpTest.cs`

**Interfaces:**
- Produces:
  - `ZLJumperComponent { float Height = 0.5f; TimeSpan Cooldown = 0.5 s; TimeSpan NextJump }`, networked and paused with its map
  - `bool ZLJumpSystem.TryJump(Entity<ZLJumperComponent?> ent)`: sets the vertical speed to `sqrt(2 * 9.8 * Height)`, 3.13 levels/s
  - `ContentKeyFunctions.ZLUp` (`Space`) and `ZLDown` (`N`), both `State` keys

- [ ] **Step 1: Write failing tests**
  - `AJumpRisesHalfALevel`: top between 0.47 and 0.5, back at 0 with no damage, no knockdown and no ceiling hit under a roof.
  - `ARunnerClearsARailing` and `ARunnerLandsOnATable`: from a sprint, with the jump 1 m before it. `AWalkerDoesNotClearIt`.
  - `AJumpUnderAHoleDoesNotReachTheNextLevel`.
  - `NoJump(lying, pulled, buckled, weightless, dead, in the air, within the cooldown, physics3D off)`.
  - `JumpingOverSoapDoesNotSlip`, `LandingOnSoapDoes`.
  - `TheJumpIsPredicted`: with a lead of 6 the client rises on the tick the key is pressed, no recorded height differs from the server's by more than 0.05 levels, and the sound plays once.
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decision 6 with `CommandBinds`, as `SharedStunSystem` does for crawling. The stock jump ability (`JumpAbilitySystem`) is left alone.
- [ ] **Step 4: Run** `Tests.ZL`, `ZLBepuTest`, `SandboxTest` (`Tools`, `DebugOpt`, `Release`) and the YAML linter. **Step 5: Commit** `Add jumping`.
- [ ] **Step 6: Measure** `MeasureOnAStation` with a real station's own items and 10 walking people. Over 5 ms: stop and report.
- [ ] **Step 7: Package a server and stop for the owner.** To try: walk, run and bump about a whole round; jump over a railing and onto a table; crawl under a table; climb by dragging; pull a crate and pull somebody, also down a stair; buckle; push crates and lockers; fall a level. Then the same with `cvar net.fakelagmin 0.2` in the server console. The second half starts after the owner reports.

## Second half: throws, shots and jetpacks

### Task 6: Throws fly in an arc

**Files:**
- Modify: `Content.Shared/_ZL/Throwing/ZLZLevelThrowingSystem.cs`, `ZLPhysics3DController.cs`
- Create: `Content.Shared/_ZL/Throwing/ZLThrowArcComponent.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLThrowTest.cs`

**Interfaces:**
- Consumes: `ThrownItemComponent.LandTime`, `ZLGetZVelocityEvent`, `ZLSharedZLevelsSystem.RefreshVelocityRaiseEvent`.
- Produces: `ZLThrowArcComponent { float Gravity }` (levels/s², networked), on a 3D body from `ThrownEvent` to `StopThrowEvent`; the difference from 9.8 is added through `ZLGetZVelocityEvent`.

- [ ] **Step 1: Write failing tests**
  - `AThrowLandsWhereStockLandsIt(3, 6, 10 tiles)`: where it comes to rest and the tick of `LandEvent`, cvar off and on, within 0.3 m and 2 ticks, with exactly one `LandEvent`.
  - `AThrowRisesNoMoreThanItShould`: the top is between 0.4 and 0.7 levels.
  - `AThrowGoesOverACrateAndHitsTheOneBehind`: over a 1 m crate halfway, and a person behind it gets `ThrowHitByEvent`.
  - `AThrowFromATableFallsFurther`; `AThrowOverAHoleFallsThrough`; `AThrowWithoutGravityFliesLevel`.
  - `AThrownPersonLandsUnhurt`: the stock jump ability and shoving still work, with no fall damage on a flat floor.
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decision 8. For flight time T, hand height h and top a above the hand, the start speed is `v = (2a + 2 * sqrt(a * (a + h))) / T` and gravity is `g = v² / 2a`, with `a = min(0.3, 9.8 * T² / 8)`. A 3 m throw comes down at about 5 levels/s, over the 4.1 that counts as a hard fall, so a throw that ends on the floor it was thrown over raises stock's one `LandEvent` and no `ZLZLevelHitEvent`. One that falls further than that lands as any fall does. With the cvar off, or for a body that is not 3D, the item flies level as it does now.
- [ ] **Step 4: Run `Tests.ZL` and the stock `Throw` and `Embed` tests. Step 5: Commit** `Throw things in an arc`.

### Task 7: Shots have a height

**Files:**
- Create: `Content.Shared/_ZL/Throwing/ZLShotHeightComponent.cs`, `ZLShotHeightSystem.cs`
- Modify: `ZLPhysics3DSystem.cs` (`TryGetHeights` knows shots), `Content.Client/_ZL/Core/ZLClientZLevelsSystem.cs` if the drawn height needs it
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLShotTest.cs`

**Interfaces:**
- Produces: `ZLShotHeightComponent { float Start; float Slope; Vector2 From }` (metres; networked), and `float ZLShotHeightSystem.HeightAt(Entity<ZLShotHeightComponent> shot)`, worked out from the distance flown, so nothing is sent while it flies. A shot is 0.1 m high.

- [ ] **Step 1: Write failing tests**
  - `AShotHitsAPersonOnTheSameFloor`; `AShotHitsAWall`; `AShotHitsAMachine` (1 m high).
  - `AnAimedShotHitsAPersonOnATable` and `AnAimedShotHitsSomeoneLyingDown`.
  - `AnUnaimedShotFliesOverSomeoneLyingDown`; `AShotFromATableFliesOverACrate`.
  - `AnUnaimedShotHitsAnAnimal`: `MobMouse`, not clicked.
  - `AJumperIsMissedOnlyWhileAboveTheShot`: missed with the feet over 0.7 m, hit below that.
  - `ShotsWithout3DHitAsBefore`: cvar off.
  - `AShotStaysOnItsLevel`: over a hole.
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decision 9 on `ProjectileShotEvent`, with `ProjectileComponent.Shooter` and `TargetedProjectileComponent`. A slope is kept within what stays between 0 and 2.5 m on the way to the target. Box2D must be asked again as a sloping shot changes height, as `Refilter` does for bodies.
- [ ] **Step 4: Run `Tests.ZL` and the stock `Gun`, `Projectile` and `Weapon` tests. Step 5: Commit** `Give shots a height`.

### Task 8: Jetpacks go up and down

**Files:**
- Create: `Content.Shared/_ZL/Movement/ZLVerticalInputComponent.cs`, `ZLJetpackLiftSystem.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Core/ZLJetpackLiftTest.cs`

**Interfaces:**
- Consumes: `ContentKeyFunctions.ZLUp` and `ZLDown`, `JetpackUserComponent`, `ZLGetZVelocityEvent`.
- Produces: `ZLVerticalInputComponent { bool Up; bool Down }`, networked to its owner.

- [ ] **Step 1: Write failing tests**
  - `HoldingUpRisesALevel`: in open space next to a two-level station, 1 level/s at most, onto the level above.
  - `LettingGoStops`: under 0.05 levels/s within 0.5 s.
  - `HoldingDownStopsAtTheFloor`; `ARoofStopsIt`.
  - `WithoutAJetpackNothingHappens`; `RunningDryStops`; `SpaceWithAJetpackOnDoesNotJump`.
  - `ItIsPredicted` with a lead of 6.
- [ ] **Step 2: Run, expect failures. Step 3: Implement** decision 10. Keys held are cleared when the player leaves the body. **Step 4: Run, expect pass. Step 5: Commit** `Steer jetpacks up and down`.

### Task 9: Ten players, cost and bandwidth

**Files:**
- Modify: `ZLPhysics3DController.cs`, `ZLPhysics3DCostTest.cs`, `ZLPhysics3DPredictionTest.cs`
- Test: the same

- [ ] **Step 1: Finish what Phase 4 left**, each with its failing test first: a client keeps a body until it is 6.5 m away (it loads at 5 m), so that one at the edge is not made anew each tick; nearness is checked before `CanTake`; a person left in mid-air has their draw order and shadow cleaned up.
- [ ] **Step 2: Write `TenPeopleOnAStation`** (`[Explicit]`, `Release`): the packed station, 10 dummy players, each walking, jumping and throwing at random for 60 s. Print the average, 99th percentile and worst tick with the cvar off and on, and the bytes of component state changed per tick within one player's view.
  Targets: at most 5 ms added to the average tick, at most 3 ms added to a client tick, and no more than 25% more bytes than with it off. Report a miss before optimising further.
- [ ] **Step 3: Write `ALongRoundLeavesNothingBehind`**: the same for 10 s, then everyone is deleted; `BodyCount` returns to what was there before, no error is logged, and no body has a height outside 0 to 1.
- [ ] **Step 4: Run** `Tests.ZL`, `ZLBepuTest`, `SandboxTest` (`Tools`, `DebugOpt`, `Release`), the YAML linter, and the whole `Content.IntegrationTests` suite once with the cvar on. Compare its failures with those of the same run with it off. **Step 5: Commit.**
- [ ] **Step 6: Fresh review of the whole phase**, one fix pass, then package a server.
- [ ] **Step 7: Owner check.** Throw over a crate and down a hole; shoot at somebody on a table and somebody lying down; take a jetpack up and down the outside of a multi-level station; then a round with as many real players as can be had, ten if possible. Tick the roadmap only after the owner reports.

## Not in this phase

- The port to the `Content.ZLevel` module, which comes next.
- Lasers, melee and clicking by height, looking up or down to aim, and shots between levels (with the 3D view).
- Items at the real height of the table they lie on. They look right today, and it matters only to a 3D view.
- Tumbling crates, ragdolls, vehicles as anything but a box, and climbing by jumping at a ledge.
- The single server tick of 105 to 150 ms, which happens without 3D physics too.

## Known risks

- Tasks 3 and 4 change how every loose thing in the game moves. That is why each compares with the cvar off, and why the owner tries it before the rest is built. `zl.physics3d 0` puts everything back.
- The tests switch the ledge grace off. In the game, with 1 s of grace, a runner already crosses a gap without jumping.
- Two things stacked under a hole, a table with a crate on it say, make a ladder to the next level. This is meant to be possible.
- Ten dummy players show the server's cost and not a network's behaviour. Only the owner's round shows that.
