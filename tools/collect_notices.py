#!/usr/bin/env python3
"""Collect declared NuGet licenses/copyrights without exporting local cache paths."""

import json
import shutil
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def collect(destination, include_runtime=False):
    assets = json.loads((ROOT / "src/bootstrap/host/LifeTracker.Host/obj/project.assets.json").read_text())
    cache = Path(next(iter(assets["packageFolders"])))
    components = []
    destination.mkdir(parents=True)
    for identity, library in sorted(assets["libraries"].items()):
        if library["type"] != "package":
            continue
        folder = cache / library["path"]
        spec = ET.parse(next(folder.glob("*.nuspec"))).getroot()

        def field(name):
            return next((e for e in spec.iter() if e.tag.rsplit("}", 1)[-1] == name), None)

        license_node = field("license")
        if license_node is None:
            raise ValueError("Dependency lacks declared license")
        name, version = identity.rsplit("/", 1)
        declaration = license_node.text
        if license_node.attrib.get("type") == "expression":
            if declaration not in {"MIT", "Apache-2.0"}:
                raise ValueError("Unreviewed dependency license")
        elif name == "SQLite" and declaration == "LICENSE.txt":
            text = (folder / "LICENSE.txt").read_text()
            if "SQLite is Public Domain" not in text:
                raise ValueError("Unreviewed SQLite license")
            (destination / "SQLite.txt").write_text(text)
        else:
            raise ValueError("Unreviewed file license")
        copyright_node = field("copyright")
        components.append(
            {
                "name": name,
                "version": version,
                "license": declaration,
                "copyright": copyright_node.text if copyright_node is not None else "",
                "package_url": f"https://www.nuget.org/packages/{name}/{version}",
            }
        )
    if include_runtime:
        runtime = {
            item["name"]: item["version"].strip("[]").split(",")[0].strip()
            for framework in assets["project"]["frameworks"].values()
            for item in framework.get("downloadDependencies", [])
            if ".App.Runtime.osx-arm64" in item["name"]
        }
        expected = {
            "Microsoft.NETCore.App.Runtime.osx-arm64": "NETCore",
            "Microsoft.AspNetCore.App.Runtime.osx-arm64": "AspNetCore",
        }
        if set(runtime) != set(expected) or set(runtime.values()) != {
            ET.parse(ROOT / "configs/dotnet/Directory.Build.props")
            .getroot()
            .findtext(".//RuntimeFrameworkVersion")
        }:
            raise ValueError("Runtime closure/version differs from the qualified SDK distribution")
        for name, label in expected.items():
            version = runtime[name]
            folder = cache / name.lower() / version
            sources = {path.name.casefold(): path for path in folder.iterdir() if path.is_file()}
            shutil.copy2(sources["license.txt"], destination / (label + "-LICENSE.txt"))
            shutil.copy2(sources["third-party-notices.txt"], destination / (label + "-NOTICES.txt"))
            components.append(
                {
                    "name": name,
                    "version": version,
                    "license": "MIT; bundled third-party notices apply",
                    "copyright": "Microsoft and contributors",
                    "package_url": f"https://www.nuget.org/packages/{name}/{version}",
                }
            )
    for name in ["MIT", "Apache-2.0"]:
        shutil.copy2(ROOT / f"configs/licenses/{name}.txt", destination / f"{name}.txt")
    inventory = {
        "format": "lifetracker-components-v1",
        "scope": "Core NuGet closure and bundled .NET runtime (including third-party notices); excludes OS frameworks"
        if include_runtime
        else "Core NuGet dependency closure, including build-only packages; excludes OS frameworks and external .NET runtime",
        "components": components,
    }
    (destination / "components.json").write_text(json.dumps(inventory, ensure_ascii=False, indent=2) + "\n")
    notices = ["LifeTracker third-party components", "", inventory["scope"], ""]
    for component in components:
        notices.extend(
            [
                component["name"] + " " + component["version"],
                component["copyright"],
                "License: " + component["license"],
                component["package_url"],
                "",
            ]
        )
    notices.append(
        "License texts accompany this file. No license for LifeTracker itself is granted by these third-party notices."
    )
    (destination / "NOTICES.txt").write_text("\n".join(notices) + "\n")
