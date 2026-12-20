"""Seed a new standalone source module from the reviewed reference revision.

The target must be new. Later module releases are built in the module repository.
"""
import argparse
import io
import json
from pathlib import Path
import tarfile

from baseline import BASE, compare, git

PROJECTS = {"Content.Shared": "Content.ZLevel.Common", "Content.Server": "Content.ZLevel.Server",
            "Content.Client": "Content.ZLevel.Client", "Content.IntegrationTests/Tests": "Tests"}


def destination(name):
    for project, module in PROJECTS.items():
        if name.startswith(project + "/"):
            return module + name[len(project):]
    return name


def seed(target):
    compare()
    target.mkdir(parents=True, exist_ok=False)
    ref = BASE["reference"]
    files = [p for paths in BASE["files"].values() for p in paths]
    archive = git("archive", "--format=tar", ref, "--", "LICENSE.TXT", *files)
    with tarfile.open(fileobj=io.BytesIO(archive)) as tar:
        for path in ["LICENSE.TXT", *files]:
            output = target / destination(path)
            output.parent.mkdir(exist_ok=True, parents=True)
            output.write_bytes(tar.extractfile(path).read())
    integrations = target / "integrations"
    integrations.mkdir()
    for hook in BASE["hooks"]:
        file = hook["path"]
        patch = git("diff", "--no-ext-diff", "--no-textconv", "--full-index", "--binary",
                    BASE["stock"], ref, "--", file)
        (integrations / (hook["id"] + ".patch")).write_bytes(patch)
    manifest = {k: v for k, v in BASE.items() if k != "files"}
    (target / "integration.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    (target / ".gitattributes").write_text("* text=auto eol=lf\n*.png -text\n*.patch -text\n",
                                           encoding="utf-8", newline="\n")
    (target / ".gitignore").write_text("__pycache__/\n/dist/\n", encoding="utf-8", newline="\n")
    print("Seeded", target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", type=Path)
    seed(parser.parse_args().target.resolve())
