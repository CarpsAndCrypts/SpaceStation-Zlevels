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


NAMESPACE = "Content.Shared.ZL.Physics3D.Bepu"


def construct_without_activator(files):
    """Hands each pool a factory. `new T()` compiles to System.Activator, which the sandbox forbids.

    Dropping the new() constraints makes the compiler point at any construction site this misses.
    """
    base = "BEPUutilities/ResourceManagement/ResourcePool.cs"
    replace(files, base, r"where T : class, new\(\)", "where T : class")
    replace(files, base, r"var toReturn = new T\(\);", "var toReturn = Factory();")
    replace(files, base, r"public Action<T> InstanceInitializer \{ get; set; \}",
            "public Action<T> InstanceInitializer { get; set; }\n\n"
            "        protected Func<T> Factory;")

    for kind in ("Locking", "Unsafe"):
        name = f"BEPUutilities/ResourceManagement/{kind}ResourcePool.cs"
        ctor = rf"public {kind}ResourcePool\("
        replace(files, name, r"where T : class, new\(\)", "where T : class")
        replace(files, name, ctor + r"int initialResourceCount, Action<T> initializer\)\s*\{",
                f"public {kind}ResourcePool(Func<T> factory, int initialResourceCount, Action<T> initializer)\n"
                "        {\n            Factory = factory;")
        replace(files, name, ctor + r"int initialResourceCount\)\s*: this\(initialResourceCount, null\)",
                f"public {kind}ResourcePool(Func<T> factory, int initialResourceCount)\n"
                "            : this(factory, initialResourceCount, null)")
        replace(files, name, ctor + r"\)\s*: this\(10\)",
                f"public {kind}ResourcePool(Func<T> factory)\n            : this(factory, 10)")

    factory = "BEPUphysics/NarrowPhaseSystems/NarrowPhasePairFactory.cs"
    replace(files, factory, r"where T : NarrowPhasePair, new\(\)", "where T : NarrowPhasePair")
    replace(files, factory, r"LockingResourcePool<T> pool = new LockingResourcePool<T>\(\);",
            "private readonly LockingResourcePool<T> pool;\n\n"
            "        public NarrowPhasePairFactory(System.Func<T> factory)\n"
            "        {\n            pool = new LockingResourcePool<T>(factory);\n        }\n")

    def with_factory(match):
        kind, item, count = match.groups()
        rest = f", {count}" if count else ""
        return f"new {kind}<{item}>(() => new {item}(){rest})"

    construction = r"new (LockingResourcePool|UnsafeResourcePool|NarrowPhasePairFactory)<(?!T>)(.+?)>\((\d*)\)"
    for name in files:
        files[name] = re.sub(construction, with_factory, files[name])


def gate_conditionals(text):
    """Turns [Conditional("X")] methods into methods whose body is under #if X: the attribute is not whitelisted."""
    attribute = re.compile(r"^[ \t]*\[Conditional\(\"(\w+)\"\)\][ \t]*\n", re.M)
    while match := attribute.search(text):
        text = text[:match.start()] + text[match.end():]
        opening = text.index("{", match.start())
        depth, end = 1, opening
        while depth:
            end += 1
            depth += {"{": 1, "}": -1}.get(text[end], 0)
        text = f"{text[:opening + 1]}\n#if {match[1]}{text[opening + 1:end]}\n#endif\n        {text[end:]}"
    return text


def replace_forbidden_types(files):
    pair = "BEPUphysics/CollisionRuleManagement/CollisionGroupPair.cs"
    replace(files, pair, r'new ArgumentNullException\("(group[AB])",\s*("[^"]*")\)', r'new ArgumentException(\2, "\1")')
    for name, text in files.items():
        text = re.sub(r"new (NotFiniteNumberException|ArithmeticException)\(", "new InvalidOperationException(", text)
        files[name] = gate_conditionals(text)


def replace_debug_calls(files):
    """System.Diagnostics.Debug is not whitelisted, and Debug and DebugOpt builds keep the calls."""
    for name, text in files.items():
        text = re.sub(r"(?:System\.Diagnostics\.)?\bDebug\.Assert\(", "Robust.Shared.Utility.DebugTools.Assert(", text)
        files[name] = re.sub(r'\bDebug\.WriteLine\("[^"]*"\);', "{ }", text)

    # An assert now throws, so a failed one must not leave a shared pool locked for the other side's thread.
    pool = "BEPUutilities/ResourceManagement/LockingBufferPool.cs"
    for call in ("var toReturn = base.TakeFromPoolIndex(poolIndex);", "base.GiveBack(buffer, poolIndex);"):
        result = "return toReturn;" if call.startswith("var") else ""
        body = [call] + ([result] if result else [])
        replace(files, pool,
                rf"locker\.Enter\(\);\s*{re.escape(call)}\s*locker\.Exit\(\);" + (rf"\s*{result}" if result else ""),
                "locker.Enter();\n            try\n            {\n                " + "\n                ".join(body)
                + "\n            }\n            finally\n            {\n                locker.Exit();\n            }")


def move_to_content_namespace(text):
    """The sandbox only allows types defined under Content namespaces."""
    return re.sub(r"^([ \t]*(?:namespace|using(?: +\w+ *=)?) +)(BEPU)", rf"\g<1>{NAMESPACE}.\2", text, flags=re.M)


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
        for pattern in (r"\[ThreadStatic\]", r"(?<![\w.>])Thread\.(Sleep|Yield|SpinWait)", r"\bAutoResetEvent\b",
                        r"\bDebug\.(Assert|Write)"):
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
    changes = subprocess.run(["git", "-C", str(source), "status", "--porcelain"],
                             capture_output=True, text=True, check=True).stdout.strip()
    if changes:
        sys.exit(f"The bepuphysics1 checkout has local changes:\n{changes}")

    files = {}
    for project in ("BEPUphysics", "BEPUutilities"):
        for path in sorted((source / project).rglob("*.cs")):
            name = path.relative_to(source).as_posix()
            if name not in DELETE:
                files[name] = path.read_text(encoding="utf-8-sig", errors="strict")

    patch(files)
    construct_without_activator(files)
    replace_forbidden_types(files)
    replace_debug_calls(files)
    files = {name: move_to_content_namespace(localise_usings(text)) for name, text in files.items()}
    check(files)

    if DEST.exists():
        shutil.rmtree(DEST)
    for name, text in files.items():
        target = DEST / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(HEADER + text, encoding="utf-8", newline="\n")
    (DEST / "LICENSE.md").write_bytes((source / "LICENSE.md").read_bytes())
    (DEST / ".editorconfig").write_text("[*.cs]\ngenerated_code = true\n", encoding="utf-8", newline="\n")
    print(f"Wrote {len(files)} files to {DEST}")


if __name__ == "__main__":
    main()
