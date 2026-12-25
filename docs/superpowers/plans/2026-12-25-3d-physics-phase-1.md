# 3D physics, Phase 1 (vendor BEPU, pass the sandbox) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** BEPUphysics v1 compiles inside `Content.Shared`, passes the client sandbox, and a vanilla-launcher client connects.

**Architecture:** A script copies BEPU into `_ZL/Physics3D/Bepu/` and applies every change to it, so the vendored tree is reproducible. A small `ZLPhysics3DSystem` creates an empty world. No gameplay changes.

**Tech Stack:** C# 14, RobustToolbox v299.2.1, `bepu/bepuphysics1` at `88243f8a688b792d4f5b617c67fce7847b2f78f0` (Apache-2.0), Python 3, NUnit.

**Spec:** `docs/superpowers/specs/2026-12-25-3d-physics-design.md`

## Global Constraints

- No edits under `RobustToolbox/`. No changes to CarpFinder or `Content.ZLevel` in this phase.
- Own code: `_ZL/` folders, `ZL` prefix, `Content.*.ZL.*` namespaces. Vendored BEPU keeps its own namespaces.
- No stock-file edits are expected. If one is unavoidable, mark it `// SpaceStation-Zlevels: reason` and add it to `.agents/upstream-touchpoints.md`.
- Never edit a vendored file by hand: change the script and run it again.
- **Ask the owner before every build, test run, or server/client start.**
- `MSB3027` / "file is locked": ask the owner to close the server and client.

## Review Focus

- Server and client in one process stepping at once: shared pools must not corrupt (test in Task 1).
- Windows and Linux builds: BEPU's `WINDOWS` blocks must not differ by platform (check in Task 1).
- Release compiles different IL from Tools: the sandbox test must pass in both (Task 2).
- Release treats warnings as errors: vendored code must add none (Task 4).
- A second world created after the first is dropped (reconnect, round restart) must work despite static pools (test in Task 1).

---

### Task 1: Vendor BEPU and prove it simulates

**Files:**
- Create: `Tools/_ZL/vendor_bepu.py`
- Create (generated): `Content.Shared/_ZL/Physics3D/Bepu/BEPUphysics/**`, `.../BEPUutilities/**`, `.../Bepu/LICENSE.md`
- Create: `Content.Shared/_ZL/Physics3D/Bepu/.editorconfig` (written by the script: `[*.cs]` / `generated_code = true`)
- Test: `Content.Tests/Shared/_ZL/Physics3D/ZLBepuTest.cs`

**Interfaces:**
- Produces: `BEPUphysics.Space` (parameterless constructor = single-threaded), `Space.ForceUpdater.Gravity`, `Space.TimeStepSettings.TimeStepDuration`, `Space.Update()` (exactly one step), `BEPUphysics.Entities.Prefabs.Box(BEPUutilities.Vector3 pos, float width, float height, float length[, float mass])`. Z is up: width = X, height = Y, length = Z.

- [ ] **Step 1: Branch.** Local `master` is 9 commits behind `origin/master` (one of them deletes `.agents/port-scripts`). Tell the owner, then `git switch -c zl-3d-physics origin/master`. If untracked files block the switch, stop and ask; do not delete them.

- [ ] **Step 2: Write the failing test**

```csharp
using System.Threading.Tasks;
using BEPUphysics;
using BEPUphysics.Entities.Prefabs;
using BEPUutilities;
using NUnit.Framework;

namespace Content.Tests.Shared.ZL.Physics3D;

[TestFixture]
public sealed class ZLBepuTest
{
    /// <summary>Drops a 1 m box from 3 m onto a floor whose top is at Z = 0 and returns its final height.</summary>
    private static float Drop()
    {
        var space = new Space();
        space.ForceUpdater.Gravity = new Vector3(0, 0, -24.5f);
        space.TimeStepSettings.TimeStepDuration = 1f / 30f;
        space.Add(new Box(new Vector3(0, 0, -0.5f), 10, 10, 1));
        var box = new Box(new Vector3(0, 0, 3), 1, 1, 1, 10);
        space.Add(box);

        for (var i = 0; i < 150; i++)
            space.Update();

        return box.Position.Z;
    }

    [Test]
    public void ABoxFallsAndRestsOnTheFloor() => Assert.That(Drop(), Is.EqualTo(0.5f).Within(0.05f));

    [Test]
    public void ASecondWorldBehavesLikeTheFirst() => Assert.That(Drop(), Is.EqualTo(Drop()).Within(0.001f));

    [Test]
    public async Task TwoThreadsSteppingAtOnceDoNotCorruptEachOther()
    {
        for (var round = 0; round < 20; round++)
        {
            var results = await Task.WhenAll(Task.Run(Drop), Task.Run(Drop));
            Assert.That(results, Is.All.EqualTo(0.5f).Within(0.05f));
        }
    }
}
```

- [ ] **Step 3: Run it, expect a compile failure** (`BEPUphysics` not found): `dotnet test Content.Tests -c Tools --filter "FullyQualifiedName~ZLBepuTest"`

- [ ] **Step 4: Write `Tools/_ZL/vendor_bepu.py`.** Usage: `python Tools/_ZL/vendor_bepu.py <bepuphysics1 checkout>`. It:
  1. Exits with an error unless the checkout's `HEAD` is the pinned commit.
  2. Deletes and recreates the destination, copying every `*.cs` under `BEPUphysics/` and `BEPUutilities/` (no demos, drawer, IK) plus `LICENSE.md` and the `.editorconfig`.
  3. Deletes `BEPUutilities/Threading/ParallelLooper.cs` and `ParallelLoopWorker.cs`. `IParallelLooper.cs` stays.
  4. Prepends to every file, keeping it UTF-8:
     ```csharp
     #undef WINDOWS
     // Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
     #nullable disable
     #pragma warning disable
     ```
     (`#undef` must precede all code; drop the source BOM before prepending.)
  5. Replaces the body of `BEPUutilities/SpinLock.cs` with a `Monitor`-backed `public class SpinLock` exposing `Enter()`, `TryEnter()`, `Exit()` on a `private readonly object`.
  6. In `ResourceManagement/BufferPools.cs`: removes the `[ThreadStatic]` field and makes `Thread` return `Locking` (`LockingBufferPool<T>` derives from `BufferPool<T>`).
  7. In `PhysicsThreadResources.cs`: removes each `[ThreadStatic]` and replaces `UnsafeResourcePool<` with `LockingResourcePool<`.
  8. Fails if any replacement matched nothing, or if `[ThreadStatic]`, `Thread.` calls (other than `BufferPools<…>.Thread`) or `AutoResetEvent` remain.

- [ ] **Step 5: Get the pinned source and run the script.** Clone `https://github.com/bepu/bepuphysics1` into an empty folder outside the repo, then run the script. Expected: exit 0, about 390 files written.

- [ ] **Step 6: Run the test again.** Expected: 3 passed. Compile errors (C# 14 against 2021 code) are fixed by adding a replacement to the script and rerunning.

- [ ] **Step 7: Check the platform rule.** `grep -rL "^#undef WINDOWS" Content.Shared/_ZL/Physics3D/Bepu --include=*.cs` prints nothing (allow for the BOM-free first line).

- [ ] **Step 8: Commit** `git add Tools/_ZL/vendor_bepu.py Content.Shared/_ZL/Physics3D Content.Tests/Shared/_ZL` with message `Vendor BEPUphysics v1 into Content.Shared`.

### Task 2: Pass the client sandbox

**Files:**
- Modify: `Tools/_ZL/vendor_bepu.py` (only if the verifier rejects something)
- Test (existing, stock): `Content.IntegrationTests/Tests/Utility/SandboxTest.cs`

**Interfaces:**
- Consumes: the vendored tree from Task 1.
- Produces: a `Content.Shared.dll` that the sandbox accepts.

- [ ] **Step 1: Run** `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~SandboxTest"`. It runs the engine's verifier (type whitelist and ILVerify) on Shared and Client.
- [ ] **Step 2: For each rejection**, add a script replacement, or add the file to the script's delete list if nothing references it (likely candidates: `Vehicle/`, `Paths/`, `UpdateableSystems/FluidVolume.cs`). Keep `Character/`: Phase 5 needs it. Rerun the script and both tests. Do not touch `Sandbox.yml`. **If something cannot pass without rewriting BEPU's algorithms, stop and report it to the owner.**
- [ ] **Step 3: Expect** Task 1's tests and `SandboxTest` passing.
- [ ] **Step 4: Run Step 1 again with `-c Release`.** Expected: passed.
- [ ] **Step 5: Commit** `Make the vendored BEPU pass the client sandbox` (skip if nothing changed).

### Task 3: An empty world in a system

**Files:**
- Create: `Content.Shared/_ZL/Physics3D/ZLPhysics3DSystem.cs`
- Modify: `Content.Shared/_ZL/ZLCVars.cs`
- Test: `Content.IntegrationTests/Tests/_ZL/Physics3D/ZLPhysics3DSystemTest.cs`

**Interfaces:**
- Consumes: `BEPUphysics.Space`.
- Produces: `public sealed partial class ZLPhysics3DSystem : EntitySystem` in `Content.Shared.ZL.Physics3D` with `public Space World { get; private set; }` (replaced by per-stack worlds in Phase 2), and `ZLCVars.Physics3DEnabled` = `CVarDef.Create("zl.physics3d", false, CVar.SERVER | CVar.REPLICATED)`.

- [ ] **Step 1: Write the failing test** (a `GameTest` fixture, styled after `Tests/_ZL/Core/ZLZLevelTileChangeTest.cs`, with a connected client). `BothSidesHaveAWorld`: `SEntMan.System<ZLPhysics3DSystem>().World` and the client's are both not null, and are not the same instance. `TheCvarIsOffByDefault`: the server's `zl.physics3d` is `false`.
- [ ] **Step 2: Run** `dotnet test Content.IntegrationTests -c Tools --filter "FullyQualifiedName~ZLPhysics3DSystemTest"`. Expected: compile failure.
- [ ] **Step 3: Implement.** `Initialize()` creates `World`, steps it once, and logs `BEPU world ready` at info level. `Update(float frameTime)` returns unless the cvar is on; otherwise sets `TimeStepDuration = frameTime` and calls `World.Update()`.
- [ ] **Step 4: Run Step 2 and `SandboxTest` again.** Expected: all pass.
- [ ] **Step 5: Commit** `Add an empty 3D physics world behind zl.physics3d`.

### Task 4: Release build and the vanilla launcher

**Files:**
- Modify: `NOTICES` or `README.md` (whichever holds third-party notices; add BEPUphysics, Apache-2.0, commit, "modified")
- Modify: `.agents/roadmap.md` (tick the first 3D.1 item only after Step 3 succeeds; the file may be untracked, so do not commit it unless it is tracked)

- [ ] **Step 1: Run** `dotnet build -c Release`. Expected: `0 Error(s)`, and no warning from `_ZL/Physics3D`.
- [ ] **Step 2: Package** with `dotnet run --project Content.Packaging server --hybrid-acz --platform win-x64`. Expected: `release/SS14.Server_win-x64.zip`.
- [ ] **Step 3: Owner check.** Unzip into an empty folder, run `Robust.Server.exe`, and in the official SS14 launcher use Direct Connect to `localhost`. Pass: the client reaches the lobby and its log contains `BEPU world ready` with no sandbox error. A local `dotnet run` client does not count.
- [ ] **Step 4: Add the notice, tick the roadmap, commit** `Credit BEPUphysics and record the Phase 1 gate`.

**Phase 1 ends here.** Phase 2 (the hit-event spike) gets its own plan.
