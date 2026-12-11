"""Package metadata and public-feed inputs for native core/DI verification."""

import hashlib
import importlib.util
import re
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

from aot_artifacts import ROOT, sha256
from release_candidate import FRAMEWORKS
from release_version import validate_version

DI_ID = "ZkLink.Extensions.DependencyInjection"
PUBLIC_FEED = "https://api.nuget.org/v3-flatcontainer"
MAXIMUM_PACKAGE_BYTES = 32 * 1024 * 1024

_spec = importlib.util.spec_from_file_location("release_packages", ROOT / "dev/release-packages.py")
_packages = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_packages)


def verify_native_inputs(assets, cache, feed, version, framework, rid, reports):
    """Check NuGet's compile and runtime selections before native publication."""
    if any(value["type"] == "project" for value in assets["libraries"].values()):
        raise ValueError("Native consumer resolved a source project")
    for package_id, report in reports.items():
        key = f"{package_id}/{version}"
        library = assets["libraries"][key]
        if library["type"] != "package":
            raise ValueError(f"{key} did not resolve to a package")
        with zipfile.ZipFile(feed / f"{package_id}.{version}.nupkg") as archive:
            expected = _packages.compiler_input(archive.namelist(), package_id, framework)
        # A reference assembly or RID-specific runtime can override the ordinary lib asset.
        for target in (framework, f"{framework}/{rid}"):
            selected = assets["targets"].get(target, {}).get(key, {})
            for kind in ("compile", "runtime"):
                if set(selected.get(kind, {})) != {expected}:
                    raise ValueError(f"Unexpected {kind} asset for {key} on {target}, expected {expected}")
        if sha256(cache / library["path"] / expected) != report["assemblySha256"][framework]:
            raise ValueError(f"Installed {key} assembly differs from the candidate")


def assembly_hashes(package, package_id):
    """Return the assembly SHA256 that consumers on each framework compile against."""
    with zipfile.ZipFile(package) as archive:
        names = archive.namelist()
        return {framework: hashlib.sha256(
            archive.read(_packages.compiler_input(names, package_id, framework))).hexdigest().upper()
            for framework in FRAMEWORKS}


def inspect_di(feed, version, revision, *, symbols=True, published_legacy_di=False, frameworks=FRAMEWORKS):
    package = feed / f"{DI_ID}.{version}.nupkg"
    _packages.inspect_package(package, DI_ID, version, revision, published_legacy_di=published_legacy_di,
                              frameworks=frameworks)
    symbol_package = package.with_suffix(".snupkg")
    if symbols:
        _packages.inspect_package(symbol_package, DI_ID, version, revision, symbols=True, frameworks=frameworks)
    return {"packageSha256": sha256(package),
            "symbolsSha256": sha256(symbol_package) if symbols else None,
            "assemblySha256": assembly_hashes(package, DI_ID)}


def public_packages(feed, version):
    version = validate_version(version)
    for package_id in ["ZkLink", DI_ID]:
        lower = package_id.lower()
        url = f"{PUBLIC_FEED}/{lower}/{version.lower()}/{lower}.{version.lower()}.nupkg"
        with urllib.request.urlopen(url, timeout=30) as response:
            data = response.read(MAXIMUM_PACKAGE_BYTES + 1)
        if len(data) > MAXIMUM_PACKAGE_BYTES:
            raise ValueError("Published native package exceeds its size bound")
        (feed / f"{package_id}.{version}.nupkg").write_bytes(data)
    core = feed / f"ZkLink.{version}.nupkg"
    with zipfile.ZipFile(core) as archive:
        metadata = ET.fromstring(archive.read("ZkLink.nuspec")).find("{*}metadata")
        revision = metadata.find("{*}repository").get("commit")
    if not revision or not re.fullmatch(r"[0-9a-f]{40}", revision):
        raise ValueError("Published native package has no full source revision")
    # Published packages may predate the net11.0 assets.
    _packages.inspect_package(core, "ZkLink", version, revision, frameworks=())
    report = {"packageId": "ZkLink", "version": version, "revision": revision,
              "origin": PUBLIC_FEED, "packageSha256": sha256(core),
              "assemblySha256": assembly_hashes(core, "ZkLink")}
    return report, inspect_di(feed, version, revision, symbols=False, frameworks=(),
                              published_legacy_di=version in {"1.0.1", "1.0.2", "1.0.3"})
