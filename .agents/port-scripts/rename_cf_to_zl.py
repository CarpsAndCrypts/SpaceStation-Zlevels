#!/usr/bin/env python3
"""Copy z-level code from CarpFinder into SpaceStation-Zlevels, renamed.

Roadmap item 0.8. It reads files from a CarpFinder checkout, never writes there,
and writes renamed copies under this repository's _ZL folders.

    # Dry run of every phase: what would go where, and what is left to fix by hand
    python .agents/port-scripts/rename_cf_to_zl.py

    # One phase, written into this repository
    python .agents/port-scripts/rename_cf_to_zl.py --phase 1 --write

    # The phase's integration tests too. They are left out unless asked for: nearly all
    # of them use CarpFinder's test map and Pathfinder test bodies, and do not compile
    # until they are rewritten for a vanilla map (roadmap 1.4 and 5.2).
    python .agents/port-scripts/rename_cf_to_zl.py --phase 1 --tests --write

    # Paths of your own (files or folders, relative to the CarpFinder root)
    python .agents/port-scripts/rename_cf_to_zl.py --paths Content.Shared/_CF/ZLevels/Flight --write

    # Somewhere else, to look at the result first
    python .agents/port-scripts/rename_cf_to_zl.py --phase 1 --write --target C:/tmp/zl-try

The CarpFinder checkout is --source, else the CARPFINDER environment variable,
else a folder named CarpFinder beside this repository. Port from its branch
`upstream-merge-299` (roadmap, "Where things stand").

What it renames
---------------
* Folders: Content.*/_CF/ZLevels/X -> Content.*/_ZL/X, _CF/Airship -> _ZL/Shuttles,
  _CF/Planet -> _ZL/Salvage, files at the root of ZLevels -> _ZL/Core, the folder
  EntitySystems -> Systems, and _CF -> _ZL under Resources.
* Namespaces the same way: Content.Shared.CF.ZLevels.Flight -> Content.Shared.ZL.Flight.
  A trailing Components, Systems, EntitySystems, Events or Prototypes is dropped,
  because a feature's files share the feature's namespace here. Duplicate `using`
  lines this leaves, and a `using` of the file's own namespace, are removed.
* Types and prototype ids, but ONLY those declared in a file on the port list
  (every phase's list, not just the one being written): CFZPhysicsComponent ->
  ZLZPhysicsComponent, and `- type: CFZPhysics` in YAML with it. "Airship" in such
  a name becomes "Shuttle". EXPLICIT below holds the names that change more.
* Locale keys defined in a ported .ftl file: cf-foo -> zl-foo.
* cf_ -> zl_ (console commands, shader files), "cf.x" -> "zl.x" (cvar names),
  `// CarpFinder` -> `// SpaceStation-Zlevels`.
* Paths of resource files that are themselves on the port list.

What it leaves alone, on purpose
--------------------------------
Any CarpFinder type, prototype id, namespace, locale key or _CF path that is NOT
on the port list keeps its CarpFinder name. The file then does not compile, or the
prototype does not load, and the name is printed in the report. That list is the
work left by hand: each entry is a Pathfinder or CarpFinder dependency to replace
with vanilla or delete (roadmap 5.1). Renaming them blindly would hide them.

It does not touch stock files. CarpFinder's marked edits in stock files are ported
by hand, one row each in .agents/upstream-touchpoints.md. It does not copy art:
textures are roadmap 0.7.

It does not overwrite a file that exists unless --force is given.
"""

from __future__ import annotations

import argparse
import os
import re
import sys
from collections import Counter
from pathlib import Path, PurePosixPath

# --------------------------------------------------------------------------------------
# The port list, by roadmap phase. Paths are relative to the CarpFinder root.
# A folder means every text file under it, less EXCLUDE.
# --------------------------------------------------------------------------------------

MANIFEST: dict[str, list[str]] = {
    # Phase 1: the network, vertical physics, seeing the level below.
    "1": [
        "Content.Shared/_CF/ZLevels/Core",
        "Content.Server/_CF/ZLevels/Core",
        "Content.Client/_CF/ZLevels/Core",
        # The core names these: the holes dug through biome ground, and settling a level's grids.
        "Content.Shared/_CF/ZLevels/CFZLevelDugHolesComponent.cs",
        "Content.Server/_CF/ZLevels/Mapping/CFZLevelSettleSystem.cs",
        "Content.Server/_CF/Adventure/CFAnchoredGridComponent.cs",
        "Content.Server/_CF/Adventure/CFAnchoredGridSystem.cs",
        "Resources/Prototypes/_CF/ZLevels/zlevels.yml",
        "Resources/Textures/_CF/Shaders/zmist.swsl",
        "Resources/Locale/en-US/_CF/zlevels.ftl",
        "Content.IntegrationTests/Tests/_CF/ZLevels/CFZLevelTest.cs",
        "Content.IntegrationTests/Tests/_CF/ZLevels/CFZLevelViewTest.cs",
        "Content.IntegrationTests/Tests/_CF/ZLevels/CFZLevelTileChangeTest.cs",
    ],
    # Phase 2: ways between levels, roofs, weather, mapping tools, anchored grids.
    "2": [
        "Content.Shared/_CF/ZLevels/Climbing",
        "Content.Shared/_CF/ZLevels/Damage/FallingDamage",
        "Content.Shared/_CF/ZLevels/Damage/SoftLanding",
        "Content.Shared/_CF/ZLevels/Damage/SoftSurface",
        "Content.Shared/_CF/ZLevels/DayCycle",
        "Content.Shared/_CF/ZLevels/Flight",
        "Content.Shared/_CF/ZLevels/Ghost",
        "Content.Shared/_CF/ZLevels/Ladder",
        "Content.Shared/_CF/ZLevels/Mapping",
        "Content.Shared/_CF/ZLevels/Pulling",
        "Content.Shared/_CF/ZLevels/Roof",
        "Content.Shared/_CF/ZLevels/Throwing",
        "Content.Shared/_CF/ZLevels/Tiles",
        "Content.Shared/_CF/ZLevels/Weather",
        "Content.Server/_CF/ZLevels/CFOpenHoleBehavior.cs",
        "Content.Server/_CF/ZLevels/Chat",
        "Content.Server/_CF/ZLevels/DayCycle",
        "Content.Server/_CF/ZLevels/Flight",
        "Content.Server/_CF/ZLevels/Ghost",
        "Content.Server/_CF/ZLevels/Mapping",
        "Content.Server/_CF/ZLevels/Roof",
        "Content.Server/_CF/ZLevels/Weather",
        "Content.Client/_CF/ZLevels/Audio",
        "Content.Client/_CF/ZLevels/Flight",
        "Content.Client/_CF/ZLevels/Ghost",
        "Content.Client/_CF/ZLevels/Roof",
        "Content.Client/_CF/ZLevels/TileVolume",
        "Resources/Prototypes/_CF/ZLevels/ladders.yml",
        "Resources/Prototypes/_CF/Entities/Structures/Stairs/stairs.yml",
        "Resources/Prototypes/_CF/Entities/Structures/Stairs/outline.yml",
        "Resources/Prototypes/_CF/Entities/Structures/Stairs/roofs.yml",
        "Resources/Prototypes/_CF/Recipes/Construction/stairs.yml",
        "Resources/Prototypes/_CF/Recipes/Construction/ladders.yml",
        "Resources/Prototypes/_CF/Recipes/Construction/Graphs/Structures/Stairs/stairs.yml",
        "Resources/Prototypes/_CF/Recipes/Construction/Graphs/Structures/Stairs/outline.yml",
        "Resources/Prototypes/_CF/Recipes/Construction/Graphs/Structures/Ladders/wooden_ladder.yml",
        "Content.IntegrationTests/Tests/_CF/ZLevels/CFZLevelRoofCastTest.cs",
        "Content.IntegrationTests/Tests/_CF/ZLevels/CFZNetworkCombineTest.cs",
        "Content.IntegrationTests/Tests/_CF/ZLevels/CFRoofBreakTest.cs",
        "Content.IntegrationTests/Tests/_CF/Adventure/CFAnchoredGridTest.cs",
        "Content.IntegrationTests/Tests/_CF/Planet/CFStateSize.cs",
    ],
    # Phase 3: the helm on a vanilla shuttle, and how a climb is drawn.
    "3": [
        "Content.Shared/_CF/Airship/CFAirshipHelm.cs",
        "Content.Shared/_CF/Airship/CFAirshipClimbScale.cs",
        "Content.Server/_CF/Airship/CFAirshipHelmSystem.cs",
        "Content.Client/_CF/Airship/CFHelmControls.cs",
        "Content.Client/_CF/Airship/CFAirshipClimbCaptureOverlay.cs",
        "Content.Client/_CF/Airship/CFAirshipClimbFloorOverlay.cs",
        "Content.Client/_CF/Airship/CFAirshipClimbScaledComponent.cs",
        "Content.Client/_CF/Airship/CFAirshipClimbVisualsSystem.cs",
        "Content.Client/_CF/Airship/CFAirshipClimbZoomSystem.cs",
        "Content.Client/_CF/Airship/CFAirshipFloorTiles.cs",
        "Content.Client/_CF/Airship/CFAirshipSpritePush.cs",
        "Resources/Prototypes/_CF/Shaders/airship.yml",
        "Resources/Textures/Shaders/_CF/cf_airship_cover.swsl",
        "Resources/Textures/Shaders/_CF/cf_screen_copy.swsl",
        "Content.IntegrationTests/Tests/_CF/Airship/CFAirshipLevelTest.cs",
        "Content.IntegrationTests/Tests/_CF/Airship/CFAirshipLandingTest.cs",
        "Content.IntegrationTests/Tests/_CF/Airship/CFAirshipClimbScaleTest.cs",
        "Content.IntegrationTests/Tests/_CF/Airship/CFAirshipClimbVisualsTest.cs",
        "Content.IntegrationTests/Tests/_CF/Airship/CFAirshipFloorTilesTest.cs",
        "Content.IntegrationTests/Tests/_CF/Airship/CFAirshipSpritePushTest.cs",
        "Content.IntegrationTests/Tests/_CF/Airship/CFHelmControlsTest.cs",
    ],
    # Phase 4: the bounded world, its build queue, and holding a shuttle in FTL.
    "4": [
        "Content.Server/_CF/Planet/CFPlanetBelowComponent.cs",
        "Content.Server/_CF/Planet/CFPlanetBelowSystem.cs",
        "Content.Server/_CF/Planet/CFPlanetBelowSystem.Bounds.cs",
        "Content.Server/_CF/Planet/CFVoyageArrivalSystem.cs",
        "Content.Server/_CF/Planet/CFHeldInFtlComponent.cs",
        "Content.Shared/_CF/Planet/CFPlanetRules.cs",
        "Content.IntegrationTests/Tests/_CF/Planet/CFPlanetRulesTest.cs",
    ],
}

# Never ported, even when a folder above takes them in (roadmap 2.1 and 2.2).
EXCLUDE: list[str] = [
    "Content.Shared/_CF/ZLevels/Ladder/CFLadderCheckComponent.cs",
    "Content.Shared/_CF/ZLevels/Ladder/CFLadderOnPurposeComponent.cs",
    "Content.Server/_CF/ZLevels/Ladder",
    "Content.Shared/_CF/ZLevels/Ledge",
    "Content.Shared/_CF/ZLevels/Void",
    "Content.Shared/_CF/ZLevels/Damage/CFZLevelDamageSystem.cs",
    "Content.Shared/_CF/ZLevels/CFChasmEdgeComponent.cs",
    "Content.Shared/_CF/ZLevels/CFChasmEdgeSystem.cs",
    "Content.Shared/_CF/ZLevels/CFFallRules.cs",
    "Content.Shared/_CF/ZLevels/CFSafeFallComponent.cs",
]

# CarpFinder feature folder -> folder here. None drops the segment (ZLevels/Flight -> Flight).
FEATURES: dict[str, str | None] = {
    "ZLevels": None,
    "Airship": "Shuttles",
    "Planet": "Salvage",
}

# Files that change feature: (part of the source path, CarpFinder feature, folder here).
# In such a file the namespace of that feature is mapped too.
FEATURE_OVERRIDES: list[tuple[str, str, str]] = [
    ("_CF/Adventure/CFAnchoredGrid", "Adventure", "Core"),
    ("_CF/Planet/CFStateSize", "Planet", "Core"),
]

# Where a file at the root of a dropped feature folder goes, and what a bare
# feature namespace becomes.
ROOT_FEATURE = "Core"

# Namespace segments dropped: a feature's files share the feature's namespace.
FLATTEN = {"Components", "Systems", "EntitySystems", "Events", "Prototypes"}

# Folder names changed on the way.
FOLDER_RENAMES = {"EntitySystems": "Systems"}

# Names that change by more than CF -> ZL and Airship -> Shuttle.
EXPLICIT: dict[str, str] = {
    "CFAirshipHelmSystem": "ZLShuttleLevelSystem",
    "CFHelmControls": "ZLShuttleLevelControls",
    "CFHelmControlsTest": "ZLShuttleControlsTest",
    "CFPlanetBelowComponent": "ZLExpeditionWorldComponent",
    "CFPlanetBelowSystem": "ZLExpeditionWorldSystem",
    "CFVoyageArrivalSystem": "ZLExpeditionArrivalSystem",
}

# What to do about a namespace the script would not map. Printed in the report.
NAMESPACE_HINTS: dict[str, str] = {
    "Adventure": "only the anchored grid is ported, as Content.Server.ZL.Core; the rest is CarpFinder's site generator",
    "Combat": "Pathfinder combat: remove the call or use the vanilla equivalent",
    "Checks": "Pathfinder checks and saves: remove",
    "Planet": "ported only in part (roadmap 4.3)",
    "Outdoors": "CarpFinder's sky world: use the mission's own atmosphere",
    "Gathering": "only HoleAllowed is wanted, moved into _ZL/Core or _ZL/Tiles (roadmap 2.5)",
}

# The second line of the header on a file ported from CrystallEdge. CarpFinder's reads
# "// CarpFinder changes: CF names and namespaces, and whatever each file's comments say."
CREDIT = "// CarpFinder and SpaceStation-Zlevels changes (birdie412):"

TEXT_EXTENSIONS = {".cs", ".xaml", ".yml", ".yaml", ".ftl", ".swsl", ".json"}
PROJECTS = ("Content.Shared", "Content.Server", "Content.Client")

# --------------------------------------------------------------------------------------
# Paths
# --------------------------------------------------------------------------------------


def override_for(rel: str) -> tuple[str, str] | None:
    for needle, feature, folder in FEATURE_OVERRIDES:
        if needle in rel:
            return feature, folder
    return None


def map_feature_parts(feature: str, rest: list[str], rel: str) -> list[str] | None:
    """rest is what follows the feature folder, file name included."""
    over = override_for(rel)
    if over and over[0] == feature:
        return [over[1], rest[-1]]
    if feature not in FEATURES:
        return None
    folder = FEATURES[feature]
    if folder is not None:
        parts = [folder] + rest
    elif len(rest) == 1:
        parts = [ROOT_FEATURE] + rest
    else:
        parts = list(rest)
    return [FOLDER_RENAMES.get(p, p) for p in parts[:-1]] + [parts[-1]]


def map_path(rel: str, rename_file) -> str | None:
    """Where a CarpFinder file goes here, or None when it has no place."""
    parts = list(PurePosixPath(rel).parts)
    if "_CF" not in parts:
        return None
    i = parts.index("_CF")
    head: list[str]
    if parts[0] in PROJECTS and i == 1 and len(parts) > 3:
        mapped = map_feature_parts(parts[2], parts[3:], rel)
        head = [parts[0], "_ZL"]
    elif parts[:2] == ["Content.IntegrationTests", "Tests"] and i == 2 and len(parts) > 4:
        mapped = map_feature_parts(parts[3], parts[4:], rel)
        head = parts[:2] + ["_ZL"]
    elif parts[0] == "Resources":
        mapped = parts[i + 1:]
        head = parts[:i] + ["_ZL"]
    else:
        return None
    if mapped is None:
        return None
    mapped[-1] = rename_file(mapped[-1])
    return "/".join(head + mapped)


# --------------------------------------------------------------------------------------
# Names
# --------------------------------------------------------------------------------------

CS_DECLARATION = re.compile(
    r"\b(?:class|struct|interface|enum|record(?:\s+(?:struct|class))?)\s+(CF[A-Z]\w*)")
YAML_ID = re.compile(r"^\s*(?:-\s*)?id:\s*[\"']?(CF[A-Z]\w*)", re.M)
FTL_KEY = re.compile(r"^(cf-[a-z0-9]+(?:-[a-z0-9]+)*)\s*=", re.M)
CF_TOKEN = re.compile(r"(?<![A-Za-z0-9_])CF[A-Z]\w*")
LOCALE_TOKEN = re.compile(r"(?<![\w-])cf-[a-z0-9]+(?:-[a-z0-9]+)*")
NAMESPACE = re.compile(
    r"\bContent\.(Shared|Server|Client|IntegrationTests\.Tests)\.CF((?:\.(?!CF[A-Z])[A-Za-z_]\w*)*)")


def new_name(token: str) -> str:
    if token in EXPLICIT:
        return EXPLICIT[token]
    return "ZL" + token[2:].replace("Airship", "Shuttle")


class Names:
    """What is declared on the port list, and so may be renamed."""

    def __init__(self) -> None:
        self.types: set[str] = set()
        self.locale: set[str] = set()

    def learn(self, rel: str, text: str) -> None:
        suffix = PurePosixPath(rel).suffix
        if suffix == ".cs":
            self.types.update(CS_DECLARATION.findall(text))
        elif suffix in (".yml", ".yaml"):
            self.types.update(YAML_ID.findall(text))
        elif suffix == ".ftl":
            self.locale.update(FTL_KEY.findall(text))

    def rename(self, token: str) -> str | None:
        if token in self.types:
            return new_name(token)
        # `- type: CFZPhysics` in YAML is the class CFZPhysicsComponent.
        if token + "Component" in self.types:
            return new_name(token + "Component")[: -len("Component")]
        return None

    def collisions(self) -> list[str]:
        seen: dict[str, str] = {}
        out = []
        for token in sorted(self.types):
            new = new_name(token)
            if new in seen:
                out.append(f"{seen[new]} and {token} both become {new}")
            seen[new] = token
        return out

    def rename_file(self, name: str) -> str:
        """A file name piece by piece: CFSharedZLevelsSystem.Constants.cs."""
        pieces = name.split(".")
        out = []
        for piece in pieces[:-1]:
            renamed = self.rename(piece)
            if renamed is None and re.fullmatch(r"CF[A-Z]\w*", piece):
                # A file is always renamed: it is here now, whatever it declares.
                renamed = new_name(piece)
            if renamed is None:
                renamed = lower_names(piece).replace("airship", "shuttle")
            out.append(renamed)
        return ".".join(out + pieces[-1:])


def lower_names(text: str) -> str:
    text = re.sub(r"(?<![A-Za-z0-9])cf_(?=[a-z])", "zl_", text)
    return text.replace("zl_airship_", "zl_shuttle_")


# --------------------------------------------------------------------------------------
# One file's text
# --------------------------------------------------------------------------------------


def map_namespace(match: re.Match, rel: str) -> str:
    project, tail = match.group(1), match.group(2)
    segments = [s for s in tail.split(".") if s]
    if not segments:
        return match.group(0)
    feature = segments[0]
    over = override_for(rel)
    if over and over[0] == feature:
        mapped = [over[1]] + segments[1:]
    elif feature in FEATURES:
        folder = FEATURES[feature]
        mapped = ([folder] if folder else []) + segments[1:]
    else:
        return match.group(0)
    mapped = [s for s in mapped if s not in FLATTEN]
    if not mapped:
        mapped = [ROOT_FEATURE]
    return f"Content.{project}.ZL." + ".".join(mapped)


USING_LINE = re.compile(r"^[ \t]*using[ \t]+([A-Za-z_][\w.]*)[ \t]*;[ \t]*\r?\n?$")
NAMESPACE_LINE = re.compile(r"^[ \t]*namespace[ \t]+([A-Za-z_][\w.]*)", re.M)


def tidy_usings(text: str) -> str:
    own = NAMESPACE_LINE.search(text)
    own_namespace = own.group(1) if own else None
    seen: set[str] = set()
    out = []
    for line in text.splitlines(keepends=True):
        using = USING_LINE.match(line)
        if using:
            name = using.group(1)
            if name == own_namespace or name in seen:
                continue
            seen.add(name)
        out.append(line)
    return "".join(out)


def transform(rel: str, text: str, names: Names, resource_paths: dict[str, str]) -> str:
    suffix = PurePosixPath(rel).suffix

    text = NAMESPACE.sub(lambda m: map_namespace(m, rel), text)
    text = CF_TOKEN.sub(lambda m: names.rename(m.group(0)) or m.group(0), text)
    text = LOCALE_TOKEN.sub(
        lambda m: "zl-" + m.group(0)[3:] if m.group(0) in names.locale else m.group(0), text)

    # Longest first, so a folder's path does not eat a file's.
    for src in sorted(resource_paths, key=len, reverse=True):
        text = text.replace(src, resource_paths[src])

    text = lower_names(text)
    text = re.sub(r'"cf\.(?=[a-z])', '"zl.', text)
    # The credit header of a file that came from CrystallEdge: both forks changed it.
    text = re.sub(
        r"// CarpFinder changes:( CF names)?",
        lambda m: CREDIT + (" names" if m.group(1) else ""),
        text)
    # Marks on single changes: `// CarpFinder: reason` and `// CarpFinder end`.
    text = re.sub(r"(//|#|<!--)(\s*)CarpFinder(?=:| end\b|[ \t]*\r?$)", r"\1\2SpaceStation-Zlevels", text, flags=re.M)
    # The same mark inside a doc comment: `/// <summary>CarpFinder: ...` and `/// CarpFinder, client only: ...`.
    text = re.sub(r"(///.*?)\bCarpFinder(?=[:,])", r"\1SpaceStation-Zlevels", text)

    if suffix == ".cs":
        text = tidy_usings(text)
    return text


# --------------------------------------------------------------------------------------
# What is left
# --------------------------------------------------------------------------------------

LEFTOVERS: list[tuple[str, re.Pattern]] = [
    ("CarpFinder type or prototype id that is not on the port list", CF_TOKEN),
    ("CarpFinder namespace", re.compile(r"\bContent\.(?:Shared|Server|Client|IntegrationTests\.Tests)\.CF(?:\.\w+)*")),
    ("path into a _CF folder", re.compile(r"[\w/.]*_CF/[\w/.\-]*")),
    # Textures are being remade in the stock style (roadmap 0.7): point these at the new art.
    ("path to CrystallEdge art or shaders", re.compile(r"[\w/.]*_CE/[\w/.\-]*")),
    ("locale key not defined in a ported .ftl file", re.compile(r"(?<![\w-])cf-[a-z0-9]+(?:-[a-z0-9]*)*")),
    ("mention of CarpFinder", re.compile(r"CarpFinder(?! and SpaceStation-Zlevels changes)")),
    ("Pathfinder wording to reword or remove", re.compile(
        r"\b(?:Pathfinder|PF2e|Player Core|Reflex|Fortitude|Athletics|Acrobatics|Grapple|Grab an Edge)\b")),
]


def find_leftovers(text: str) -> list[tuple[int, str, str]]:
    found = []
    for number, line in enumerate(text.splitlines(), 1):
        for kind, pattern in LEFTOVERS:
            for match in pattern.finditer(line):
                found.append((number, kind, match.group(0)))
    return found


# --------------------------------------------------------------------------------------
# Running
# --------------------------------------------------------------------------------------


def read_text(path: Path) -> tuple[str, bool]:
    raw = path.read_bytes()
    bom = raw.startswith(b"\xef\xbb\xbf")
    return raw[3:].decode("utf-8") if bom else raw.decode("utf-8"), bom


def write_text(path: Path, text: str, bom: bool) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes((b"\xef\xbb\xbf" if bom else b"") + text.encode("utf-8"))


def excluded(rel: str) -> bool:
    return any(rel == e or rel.startswith(e + "/") for e in EXCLUDE)


def expand(source: Path, entries: list[str]) -> tuple[list[str], list[str], list[str]]:
    """Files to port, files skipped as not text, entries that do not exist."""
    files: list[str] = []
    skipped: list[str] = []
    missing: list[str] = []
    for entry in entries:
        entry = entry.replace("\\", "/").strip("/")
        path = source / entry
        if path.is_file():
            candidates = [entry]
        elif path.is_dir():
            candidates = sorted(
                p.relative_to(source).as_posix() for p in path.rglob("*") if p.is_file())
        else:
            missing.append(entry)
            continue
        for rel in candidates:
            if excluded(rel):
                continue
            if PurePosixPath(rel).suffix.lower() not in TEXT_EXTENSIONS:
                skipped.append(rel)
            elif rel not in files:
                files.append(rel)
    return files, skipped, missing


def main() -> int:
    here = Path(__file__).resolve()
    repo = here.parents[2]

    parser = argparse.ArgumentParser(
        description="Copy z-level code from CarpFinder into this repository, renamed. A dry run unless --write.")
    parser.add_argument("--source", help="CarpFinder checkout (default: $CARPFINDER, else ../CarpFinder)")
    parser.add_argument("--target", help="where to write (default: this repository)")
    parser.add_argument("--phase", action="append", choices=sorted(MANIFEST),
                        help="roadmap phase to port; may be given more than once (default: all)")
    parser.add_argument("--paths", nargs="+", help="files or folders to port instead of a phase")
    parser.add_argument("--tests", action="store_true",
                        help="include the phase's integration tests (left out by default: they need a vanilla "
                             "test map and vanilla mobs before they compile, roadmap 1.4 and 5.2)")
    parser.add_argument("--write", action="store_true", help="write the files")
    parser.add_argument("--force", action="store_true", help="overwrite files that exist")
    parser.add_argument("--report", help="also write the report to this file")
    parser.add_argument("--quiet", action="store_true", help="leave the per-line list out of the report")
    args = parser.parse_args()

    source = Path(args.source or os.environ.get("CARPFINDER") or repo.parent / "CarpFinder").resolve()
    target = Path(args.target).resolve() if args.target else repo

    if not (source / "Content.Shared" / "_CF").is_dir():
        print(f"error: {source} is not a CarpFinder checkout (no Content.Shared/_CF)", file=sys.stderr)
        return 2
    if target == source or source in target.parents:
        print("error: the target is inside the CarpFinder checkout", file=sys.stderr)
        return 2

    lines: list[str] = []

    def say(text: str = "") -> None:
        lines.append(text)

    # Everything on the port list, to learn what may be renamed.
    listed, _, _ = expand(source, [e for phase in MANIFEST.values() for e in phase])
    if args.paths:
        wanted, skipped, missing = expand(source, args.paths)
    else:
        phases = args.phase or sorted(MANIFEST)
        entries = [e for p in phases for e in MANIFEST[p]]
        if not args.tests:
            entries = [e for e in entries if not e.startswith("Content.IntegrationTests/")]
        wanted, skipped, missing = expand(source, entries)

    names = Names()
    texts: dict[str, tuple[str, bool]] = {}
    for rel in dict.fromkeys(listed + wanted):
        try:
            texts[rel] = read_text(source / rel)
        except UnicodeDecodeError:
            skipped.append(rel)
            continue
        names.learn(rel, texts[rel][0])
    wanted = [rel for rel in wanted if rel in texts]

    # Resource files on the list, as the game names them: /Textures/_CF/Shaders/zmist.swsl.
    resource_paths: dict[str, str] = {}
    for rel in texts:
        if rel.startswith("Resources/"):
            mapped = map_path(rel, names.rename_file)
            if mapped:
                resource_paths[rel[len("Resources"):]] = mapped[len("Resources"):]

    say(f"source: {source}")
    say(f"target: {target}")
    say(f"mode:   {'WRITE' if args.write else 'dry run (nothing is written; add --write)'}")
    say()

    for problem in names.collisions():
        say(f"NAME COLLISION: {problem}. Add one of them to EXPLICIT.")
    for entry in missing:
        say(f"NOT FOUND in the source: {entry}")
    for rel in skipped:
        say(f"skipped, not a text file: {rel}")
    if missing or skipped or names.collisions():
        say()

    written = unchanged = refused = unplaced = 0
    by_file: dict[str, list[tuple[int, str, str]]] = {}
    say("Files")
    for rel in wanted:
        dest = map_path(rel, names.rename_file)
        if dest is None or "/_ZL/" not in "/" + dest:
            say(f"  NO PLACE for {rel}: add its feature to FEATURES or FEATURE_OVERRIDES")
            unplaced += 1
            continue
        text, bom = texts[rel]
        result = transform(rel, text, names, resource_paths)
        leftovers = find_leftovers(result)
        if leftovers:
            by_file[dest] = leftovers
        note = ""
        if args.write:
            out = target / dest
            if out.exists() and not args.force:
                old, _ = read_text(out)
                if old == result:
                    unchanged += 1
                    note = "  (already there, the same)"
                else:
                    refused += 1
                    note = "  (EXISTS and differs: not overwritten, use --force)"
            else:
                write_text(out, result, bom)
                written += 1
        say(f"  {rel}\n    -> {dest}  [{len(leftovers)} left]{note}")
    say()

    if by_file:
        tokens: Counter = Counter()
        kinds: dict[str, str] = {}
        for found in by_file.values():
            for _, kind, token in found:
                tokens[token] += 1
                kinds[token] = kind
        say("Left to fix by hand, most common first")
        for token, count in tokens.most_common():
            hint = ""
            match = re.fullmatch(r"Content\.[\w.]*?\.CF\.(\w+)(?:\.\w+)*", token)
            if match and match.group(1) in NAMESPACE_HINTS:
                hint = f"  ({NAMESPACE_HINTS[match.group(1)]})"
            say(f"  {count:4d}  {token}  [{kinds[token]}]{hint}")
        say()
        if not args.quiet:
            say("Where")
            for dest, found in by_file.items():
                say(f"  {dest}")
                for number, kind, token in found:
                    say(f"    line {number}: {token}  [{kind}]")
            say()

    total_left = sum(len(v) for v in by_file.values())
    say(f"{len(wanted)} files, {total_left} names left in {len(by_file)} of them"
        + (f", {unplaced} with no place" if unplaced else ""))
    if args.write:
        say(f"written {written}, already the same {unchanged}, not overwritten {refused}")

    report = "\n".join(lines) + "\n"
    sys.stdout.write(report)
    if args.report:
        Path(args.report).write_text(report, encoding="utf-8")
    return 1 if (missing or unplaced or refused or names.collisions()) else 0


if __name__ == "__main__":
    sys.exit(main())
