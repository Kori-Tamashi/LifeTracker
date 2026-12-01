#!/usr/bin/env python3
"""Deterministic product-only tree. Never merge engineering files into main."""

import argparse
import fnmatch
import hashlib
import json
import re
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
REPOSITORY = "Kori-Tamashi/LifeTracker"


def git(*args, binary=False):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=not binary)


def snapshot(ref=None):
    if ref:
        names = git("ls-tree", "-r", "--name-only", ref).splitlines()
        return {name: git("show", f"{ref}:{name}", binary=True) for name in names}
    names = git("ls-files", "--cached", "--others", "--exclude-standard", "-z").split("\0")
    return {
        name: (ROOT / name).read_bytes()
        for name in names
        if name and (ROOT / name).is_file() and not (ROOT / name).is_symlink()
    }


def digest(files):
    value = hashlib.sha256()
    for name, content in sorted(files.items()):
        value.update(name.encode() + b"\0" + hashlib.sha256(content).digest())
    return value.hexdigest()


def product(files, revision, tree):
    if not re.fullmatch("[0-9a-f]{40}", revision) or not re.fullmatch("[0-9a-f]{40}", tree):
        raise ValueError("Immutable source commit and tree are required")
    output = {}
    for name, content in files.items():
        path = PurePosixPath(name)
        source = name.startswith("src/") and path.suffix in {".cs", ".csproj", ".json", ".sql", ".swift"}
        user = name.startswith("docs/user/") and name != "docs/user/README.md"
        configuration = name in {
            "configs/dotnet/Directory.Build.props",
            "configs/macos/Info.plist",
            "configs/api/routes.json",
            "configs/licenses/MIT.txt",
            "configs/licenses/Apache-2.0.txt",
        }
        if source or user or configuration:
            if "/Tests/" in name or any(
                part in {"bin", "obj", ".build", "TestResults"} for part in path.parts
            ):
                raise ValueError("Generated/test content cannot be published as product source")
            output[name] = content
    readme = files["docs/user/README.md"].decode()
    readme = re.sub(r"\]\((?!https?:|#)([^)]+)\)", r"](docs/user/\1)", readme)
    output["README.md"] = readme.encode()
    solution = ET.fromstring(files["configs/dotnet/LifeTracker.slnx"])
    for folder in list(solution):
        if folder.attrib.get("Name", "").startswith("/tests/"):
            solution.remove(folder)
    ET.indent(solution, space="  ")
    output["configs/dotnet/LifeTracker.slnx"] = ET.tostring(solution) + b"\n"
    used = {
        item.attrib["Include"]
        for name, content in output.items()
        if name.endswith(".csproj")
        for item in ET.fromstring(content).iter("PackageReference")
    }
    packages = ET.fromstring(files["configs/dotnet/Directory.Packages.props"])
    for group in packages.findall("ItemGroup"):
        for package in list(group):
            if package.attrib.get("Include") not in used:
                group.remove(package)
    ET.indent(packages, space="  ")
    output["configs/dotnet/Directory.Packages.props"] = ET.tostring(packages) + b"\n"
    sdk = json.loads(files["configs/dotnet/global.json"])
    sdk.pop("test", None)
    output["configs/dotnet/global.json"] = (json.dumps(sdk, indent=2) + "\n").encode()
    output[".gitignore"] = b"var/\n**/bin/\n**/obj/\n**/.build/\n.DS_Store\n"
    # A pipeline upgrade is explicit; ordinary product publications keep entrypoints stable.
    bootstrap = json.loads(files.get("configs/delivery/bootstrap.json", b"{}"))
    if bootstrap and bootstrap.get("format") != 1:
        raise ValueError("Unsupported workflow bootstrap format")
    workflow_revision = bootstrap.get("workflow_revision", revision)
    if not re.fullmatch("[0-9a-f]{40}", workflow_revision):
        raise ValueError("Immutable workflow revision is required")
    for workflow in ["ci", "cd"]:
        template = files[f"configs/delivery/main-{workflow}.yml"].decode()
        output[f".github/workflows/{workflow}.yml"] = template.replace(
            "__ENGINEERING_SHA__", workflow_revision
        ).encode()
    metadata = {
        "format": 1,
        "source_revision": revision,
        "source_tree": tree,
        "workflow_revision": workflow_revision,
        "files_sha256": digest(output),
    }
    output["configs/product.json"] = (json.dumps(metadata, indent=2) + "\n").encode()
    validate(output)
    return output


def validate(files):
    if set(name for name in files if name.startswith(".github/")) != {
        ".github/workflows/ci.yml",
        ".github/workflows/cd.yml",
    }:
        raise ValueError("Product must contain only CI/CD workflow entrypoints")
    for name in files:
        if not (
            name in {"README.md", ".gitignore", "configs/product.json"}
            or name.startswith(
                (
                    "src/",
                    "docs/user/",
                    "configs/dotnet/",
                    "configs/macos/",
                    "configs/api/",
                    "configs/licenses/",
                    ".github/workflows/",
                )
            )
        ):
            raise ValueError("Non-product file: " + name)
        if "AGENTS.md" in name or name.startswith(("tests/", "tools/")):
            raise ValueError("Engineering file in product tree")
    # Verify local links and every project reference in the filtered tree, not the engineer checkout.
    for name, content in files.items():
        if name.endswith(".md"):
            for link in re.findall(r"\]\(([^)]+)\)", content.decode()):
                if re.match(r"[a-zA-Z][a-zA-Z0-9+.-]*:|#", link):
                    continue
                target = str(Path(name).parent / link.split("#", 1)[0])
                normalized = str(Path("/" + target).resolve()).lstrip("/")
                if normalized not in files:
                    raise ValueError(f"{name}: missing product link {link}")
        if name.endswith(".csproj"):
            for item in ET.fromstring(content).iter():
                if (
                    item.tag not in {"ProjectReference", "EmbeddedResource", "Content", "None"}
                    or "Include" not in item.attrib
                ):
                    continue
                target = str((Path("/") / Path(name).parent / item.attrib["Include"]).resolve()).lstrip("/")
                if not any(fnmatch.fnmatchcase(candidate, target) for candidate in files):
                    raise ValueError(f"{name}: missing product project reference or resource {target}")
    metadata = json.loads(files["configs/product.json"])
    if metadata["files_sha256"] != digest(
        {name: content for name, content in files.items() if name != "configs/product.json"}
    ):
        raise ValueError("Product tree digest mismatch")


def generate(ref=None):
    revision = git("rev-parse", ref or "HEAD").strip()
    tree = git("rev-parse", f"{revision}^{{tree}}").strip()
    files = snapshot(ref)
    verify_bootstrap(files)
    return product(files, revision, tree)


def verify_bootstrap(files):
    if "configs/delivery/bootstrap.json" not in files:
        return  # Seed commit, never operational promotion.
    bootstrap = json.loads(files["configs/delivery/bootstrap.json"])
    revision = bootstrap.get("workflow_revision", "")
    if bootstrap.get("format") != 1 or not re.fullmatch("[0-9a-f]{40}", revision):
        raise ValueError("Invalid immutable workflow bootstrap")
    if git("cat-file", "-t", revision).strip() != "commit":
        raise ValueError("Workflow bootstrap must name a commit")
    for name in (
        ".github/workflows/ci.yml",
        ".github/workflows/cd.yml",
        "configs/delivery/main-ci.yml",
        "configs/delivery/main-cd.yml",
    ):
        if files[name] != git("show", f"{revision}:{name}", binary=True):
            raise ValueError("Pipeline changed without upgrading workflow_revision: " + name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["check", "export", "compare"])
    parser.add_argument("--source-ref")
    parser.add_argument("--product-ref")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    expected = generate(args.source_ref)
    if args.command == "export":
        if not args.output:
            parser.error("export requires --output")
        args.output.mkdir(parents=True, exist_ok=False)
        for name, content in expected.items():
            path = args.output / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(content)
    elif args.command == "compare":
        if not args.product_ref:
            parser.error("compare requires --product-ref")
        actual = snapshot(args.product_ref)
        validate(actual)
        if actual != expected:
            raise ValueError("Published tree differs from deterministic product of tested source")
    print(f"Product publication: {len(expected)} files; engineering content excluded.")


if __name__ == "__main__":
    main()
