# 3D physics for SpaceStation-Zlevels: design

Status: approved by the owner. Written 25 December 2026.

## Intent

Give the z-level fork real 3D physics for bodies, walls and ordinary entities, using BEPUphysics v1. It is the base
for two later additions: a 3D view (from SS12) and 3D atmospherics (Numos).

## Goals

- BEPU fully owns the motion and collision response of 3D bodies: mobs, items, loose structures, thrown things, shots.
- Walls, floors and other anchored solids exist as 3D colliders.
- Players join with the vanilla SS14 launcher.
- Lands in `SpaceStation-Zlevels` first, then in the `Content.ZLevel` module.

## Non-goals (this round)

- 3D visuals and atmospherics. Both are on the roadmap.
- Bit-exact determinism. The server is authoritative and the client is corrected by it.

## Anti-goals

- Any edit under `RobustToolbox/`.
- Any change to CarpFinder.
- Stock behaviour (doors, pulling, hits, slipping) silently stopping on 3D bodies.
- Colliders as networked entities.

## Constraints

- `_ZL/` folders, `ZL` prefix, `Content.*.ZL.*` namespaces. Stock-file edits are marked `// SpaceStation-Zlevels:` and
  listed in `.agents/upstream-touchpoints.md`.
- No builds, server or client starts, or test runs without the owner's approval.
- The client sandbox checks the whole assembly, unused code included.

## Approaches

| | What it is | Trade-off |
|---|---|---|
| A | Box2D keeps flat movement; BEPU handles height, flight and 3D geometry | Least work, stock behaviour untouched; not fully 3D |
| **B (picked)** | BEPU owns motion and collision of 3D bodies | True 3D movement and collision; stock interactions must be bridged |
| Own solver | A small tile-grid solver instead of BEPU | Far less code; not a general physics engine, and BEPU was asked for |

The owner picked B.

## What B means against the engine

`StartCollideEvent` has an engine-only constructor, so Content cannot raise it. About 45 files handle it (about 17 more
handle `EndCollideEvent`, 11 `PreventCollideEvent`, and 43 set velocities or impulses). So Box2D is not removed. It stays as
**messenger and index**:

- Fixtures, lookups, raycasts, contacts and hit events stay Box2D's.
- Before the solve, after the movement and friction controllers, the body's velocity is read as what it *wants* to do.
- After the solve, BEPU steps and its position and velocity overwrite Box2D's result.
- `PreventCollideEvent` (public) cancels Box2D pairs whose height ranges do not overlap.
- BEPU shapes are slightly smaller than the fixtures, so things BEPU holds in contact still overlap for Box2D.

Two problems with that, both from the engine's step order (controllers, then contacts and their handlers, then solve,
then after-solve; `SharedPhysicsSystem.cs`, `SimulateWorld`):

- A velocity or impulse set by a hit handler would be overwritten. It has to be kept, as a change on top of what BEPU
  applies. The handler's change and the solver's impulses both land on the same field with no hook between them, so how
  to separate them is for the spike to settle.
- A handler runs a tick after BEPU has already bounced the body, so it sees the wrong speed. Impact damage
  (`DamageOnHighSpeedImpactSystem`) would silently stop. The body's approach speed has to be on `PhysicsComponent`
  when handlers run.

This is unproven. Phase 2 opens with a spike that must show: hits still fire (shot, thrown item, mob walking into a
door), PreventCollide is re-evaluated when height changes, nothing jitters, and prediction holds. If it fails, stop and
ask. The spike must also show that handler velocity changes survive and that impact damage still triggers. The fallback is our own collision event plus edits to the stock handlers, which is many times the upstream edits.

## Design

### Library
`Content.Shared/_ZL/Physics3D/Bepu/`, from `bepu/bepuphysics1` commit `88243f8` (Apache-2.0), moved under
`Content.Shared.ZL.Physics3D.Bepu.*` (the sandbox only allows types in `Content` namespaces), keeping its
licence, with `#nullable disable`, and listed in the notices. BEPUphysics plus BEPUutilities is about 88,500 lines.
The `unsafe` code is all behind `ALLOWUNSAFE`, which stays
undefined. The problems are its thread primitives and `[ThreadStatic]` pools. Each world is stepped on one thread, but server and client can
share a process, so shared pools stay locked (`Monitor`, which the sandbox allows). Prune
what nothing uses (vehicles, paths, fluids, demos). Whether the rest passes ILVerify and the sandbox is what Phase 1
finds out.

### Worlds and units
- One world per z-network (stack), one for each map outside a stack. A world per map would stop a falling body at every
  floor.
- 1 tile = 1 m across. A level is 2.5 m. World height = (depth + local height) x 2.5.
- Gravity is scaled by 2.5 too, and speeds are reported to existing code in levels per second, so jump, fall and damage
  tuning carries over.

### Components
- `ZLPhysicsBody3DComponent`: mass, shape, height, restitution, friction, body type, angular velocity.
- `ZLTransform3DComponent`: exposes 3D position, rotation and scale. It networks only rotation. X and Y stay in
  `TransformComponent`, and height and vertical speed stay in `ZLZPhysicsComponent`, so nothing is sent twice and stairs,
  flight and fall damage keep reading what they read now.
- A body BEPU owns is skipped by the old vertical step in `ZLZPhysicsController`.
- Level changes remain the server's: when height leaves 0..1 the entity moves map as it does today.

### Static geometry
- Never entities and never networked. Server and client build them from tile and anchored-entity data they already have.
- Grouped per 16x16 grid chunk, built only near awake bodies, rebuilt on tile change, anchor, unanchor, or a collision
  toggle (doors).
- Walls fill the level (1 x 1 x 2.5 m). Lower things (tables, railings) get their own height. Empty tiles get no floor.
- Moving grids (shuttles) carry their colliders with them.

### Prediction
The components are the truth. A predicting client reloads its BEPU world from them each replayed tick: its own body is
dynamic, others are kinematic. The server keeps its world running. Differences are corrected by server state.

### Errors
A body with a non-finite position or speed is reset to its last good state and logged. A world is destroyed with its
stack.

## Decided by the owner, 25 December 2026
- Lasers, melee and clicking ignore height until the visuals stage.
- A jump clears tables and railings but cannot reach the next level. Mobs can stand on tables. Crouch lets a mob pass
  under things, using the existing crawling.

## Phases and gates

1. Vendor BEPU, add `ZLPhysics3DSystem` stepping an empty world. Gate: Release build, vanilla launcher connects.
2. Messenger spike, then components, worlds and the bridge. Gate: the spike's four points.
3. Floors, walls, anchored solids, shuttles; map save/load round trip.
4. Client prediction; extend the existing 2.5D offset to 3D bodies and add drop shadows.
5. Jump, Crouch, JetpackUp, JetpackDown (stock input files, marked edits); BEPU's character controller for mobs;
   throws and shots in 3D; tick timing counters; bandwidth measured by extending `ZLStateSize`; 10-client test.

When the physics round passes in the fork it is ported to the module in one go.

## Calls made by the writer (change any)
- A `zl.physics3d` cvar, on by default since Phase 3 (the owner's choice, 25 December 2026). When on it covers stack maps and ordinary maps.
- In the module it is a separate install option, off by default; without it BEPU is not copied or compiled.
- Resting items are not BEPU bodies until something disturbs them.
- Budget: BEPU takes at most 5 ms of a server tick with 10 players on a station.

## Left to the builder
File layout inside `Physics3D/`, default masses and shapes per stock base, how much of BEPU to prune, test design.

## Risks
- BEPU v1 was last committed in August 2021 and may need more than stripping to pass verification.
- The messenger bridge (above).
- Server tick cost with every item a BEPU body. Sleeping bodies and on-demand chunks are the mitigation; unmeasured.
- The roadmap records the z-level base as not behaviour-checked in places. Bugs there may look like physics bugs.
