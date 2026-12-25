"""Copies BEPUphysics v1 into Content.Shared and applies every change the client sandbox needs.

Usage: python Tools/_ZL/vendor_bepu.py <checkout of https://github.com/bepu/bepuphysics1>

The vendored tree is generated. Change this script and run it again; never edit the output.
"""

import pathlib
import re
import shutil
import subprocess
import sys

COMMIT = "88243f8a688b792d4f5b617c67fce7847b2f78f0"
ROOT = pathlib.Path(__file__).resolve().parents[2]
DEST = ROOT / "Content.Shared/_ZL/Physics3D/Bepu"

HEADER = """#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
"""

# Thread workers: each world is stepped on one thread.
DELETE = [
    "BEPUutilities/Threading/ParallelLooper.cs",
    "BEPUutilities/Threading/ParallelLoopWorker.cs",
]

SPIN_LOCK = """using System.Threading;

namespace BEPUutilities
{
    /// <summary>
    /// BEPU's busy-wait lock, replaced with a Monitor lock: the sandbox forbids the thread calls it spun with.
    /// </summary>
    public class SpinLock
    {
        private readonly object gate = new object();

        public void Enter()
        {
            Monitor.Enter(gate);
        }

        public bool TryEnter()
        {
            return Monitor.TryEnter(gate);
        }

        public void Exit()
        {
            Monitor.Exit(gate);
        }
    }
}
"""


def replace(files, name, pattern, new):
    """Replaces every match of a regex in one vendored file and fails if there is none."""
    files[name], count = re.subn(pattern, new, files[name])
    if not count:
        sys.exit(f"{name}: nothing matched {pattern!r}")


def patch(files):
    files["BEPUutilities/SpinLock.cs"] = SPIN_LOCK

    # [ThreadStatic] is not on the sandbox whitelist. Server and client can share a process, so the pools that were
    # one per thread become locking pools.
    pools = "BEPUutilities/ResourceManagement/BufferPools.cs"
    replace(files, pools, r"\[ThreadStatic\]\s*private static BufferPool<T> threadPool;\s*", "")
    replace(files, pools, r"get \{ return threadPool \?\? \(threadPool = new BufferPool<T>\(\)\); \}",
            "get { return Locking; }")

    resources = "BEPUphysics/PhysicsThreadResources.cs"
    replace(files, resources, r"\[ThreadStatic\]\s*", "")
    replace(files, resources, r"UnsafeResourcePool<", "LockingResourcePool<")


def localise_usings(text):
    """Repeats a file's usings inside its namespaces.

    Content.Shared has global usings of Robust namespaces whose Entity<T> and MathHelper clash with BEPU's. A using
    inside a namespace beats a global one.
    """
    start = re.search(r"^\s*namespace\b", text, re.M)
    if not start:
        return text
    usings = re.findall(r"^[ \t]*using [\w.]+(?: *= *[\w.<>, ]+)?;", text[:start.start()], re.M)
    block = "".join(f"\n    {line.strip()}" for line in usings)
    return re.sub(r"^[ \t]*namespace [\w.]+\s*\{", lambda match: match.group(0) + block, text, flags=re.M)


def check(files):
    for name, text in files.items():
        code = re.sub(r"//.*", "", text)
        for pattern in (r"\[ThreadStatic\]", r"(?<![\w.>])Thread\.(Sleep|Yield|SpinWait)", r"\bAutoResetEvent\b"):
            if re.search(pattern, code):
                sys.exit(f"{name}: still contains {pattern!r}")


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    source = pathlib.Path(sys.argv[1])
    head = subprocess.run(["git", "-C", str(source), "rev-parse", "HEAD"],
                          capture_output=True, text=True, check=True).stdout.strip()
    if head != COMMIT:
        sys.exit(f"Expected bepuphysics1 at {COMMIT}, found {head}")

    files = {}
    for project in ("BEPUphysics", "BEPUutilities"):
        for path in sorted((source / project).rglob("*.cs")):
            name = path.relative_to(source).as_posix()
            if name not in DELETE:
                files[name] = path.read_text(encoding="utf-8-sig", errors="strict")

    patch(files)
    files = {name: localise_usings(text) for name, text in files.items()}
    check(files)

    shutil.rmtree(DEST, ignore_errors=True)
    for name, text in files.items():
        target = DEST / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(HEADER + text, encoding="utf-8", newline="\n")
    (DEST / "LICENSE.md").write_bytes((source / "LICENSE.md").read_bytes())
    (DEST / ".editorconfig").write_text("[*.cs]\ngenerated_code = true\n", encoding="utf-8", newline="\n")
    print(f"Wrote {len(files)} files to {DEST}")


if __name__ == "__main__":
    main()
