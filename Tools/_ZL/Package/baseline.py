"""Reproduce the audited reference tree in a private Git index."""
import json
import os
from pathlib import Path
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
BASE = json.loads((HERE / "baseline.json").read_text(encoding="utf-8"))


def git(*args, data=None, env=None):
    return subprocess.run(["git", *args], cwd=ROOT, env=env, input=data,
                          stdout=subprocess.PIPE, check=True).stdout


def compare():
    stock, ref = BASE["stock"], BASE["reference"]
    files = [path for paths in BASE["files"].values() for path in paths]
    edits = [hook["path"] for hook in BASE["hooks"]]
    expected = sorted(["A\t" + p for p in files] + ["M\t" + p for p in edits])
    actual = git("diff", "--name-status", "--no-renames", stock, ref).decode().splitlines()
    if sorted(actual) != expected or len(expected) != 219:
        raise ValueError(f"Unclassified or repeated changes: {set(actual) ^ set(expected)}")
    for rev in (stock, ref):
        if git("rev-parse", rev + ":RobustToolbox").decode().strip() != BASE["engine"]:
            raise ValueError(f"Unexpected RobustToolbox pin at {rev}")
    patch = git("diff", "--no-ext-diff", "--no-textconv", "--binary", "--full-index",
                "--no-renames", stock, ref, "--", *files, *edits)
    with tempfile.TemporaryDirectory() as tmp:
        env = dict(os.environ, GIT_INDEX_FILE=str(Path(tmp) / "index"))
        git("read-tree", stock, env=env)
        git("apply", "--cached", "--whitespace=nowarn", "-", data=patch, env=env)
        tree = git("write-tree", env=env).strip()
    if tree != git("rev-parse", ref + "^{tree}").strip():
        raise ValueError("Reconstructed Git tree differs from the reference")
    print(f"Reference tree {tree.decode()} matches, including binary resources.")
    for name, paths in BASE["files"].items():
        hooks = sum(h["id"].startswith(name + ".") for h in BASE["hooks"])
        print(f"{name}: {len(paths)} new, {hooks} host edits")
    print(f"{len(files)} added + {len(edits)} modified. Engine {BASE['engine']} unchanged.")


if __name__ == "__main__":
    compare()
