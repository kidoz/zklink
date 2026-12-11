#!/usr/bin/env python3
"""Verify public package contents, fresh public-only consumption and indexed symbols."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

from core_package_artifacts import ROOT, sha256
from release_candidate import FRAMEWORKS, asset
from release_version import validate_version

PUBLIC_SOURCE = "https://api.nuget.org/v3/index.json"
SYMBOL_SOURCE = "https://symbols.nuget.org/download/symbols"
COMMAND_GUARD_SECONDS = 120
INDEXING_GUARD_SECONDS = 600
HTTP_GUARD_SECONDS = 20
POLL_SECONDS = 10
MAXIMUM_DOWNLOAD_BYTES = 64 * 1024 * 1024


def download(url, *, headers=None):
    deadline = time.monotonic() + INDEXING_GUARD_SECONDS
    while True:
        try:
            request = urllib.request.Request(url, headers=headers or {})
            with urllib.request.urlopen(request, timeout=HTTP_GUARD_SECONDS) as response:
                content = response.read(MAXIMUM_DOWNLOAD_BYTES + 1)
            if len(content) > MAXIMUM_DOWNLOAD_BYTES:
                raise ValueError("Published artifact exceeds its download bound")
            return content
        except urllib.error.HTTPError as error:
            if error.code not in {404, 408, 429, 500, 502, 503, 504} or time.monotonic() >= deadline:
                raise
        if time.monotonic() >= deadline:
            raise TimeoutError("Public indexing verification exceeded its guard")
        time.sleep(POLL_SECONDS)


def verify_indexed_symbols(package_id, symbol_package, reports, run):
    """Compare every indexed PDB with its original framework-specific symbol asset."""
    hashes = {}
    filename = package_id + ".pdb"
    with zipfile.ZipFile(symbol_package) as archive:
        for framework in FRAMEWORKS:
            report = reports[framework]
            pdb = download(f"{SYMBOL_SOURCE}/{filename}/{report['symbolServerKey']}/{filename}",
                           headers={"SymbolChecksumValidationSupported": "1",
                                    "SymbolChecksum": "SHA256:" + report["pdbChecksumSha256"]})
            if pdb != archive.read(asset(package_id, framework, ".pdb")):
                raise ValueError(f"Indexed symbols differ from release for {package_id} on {framework}")
            (run / framework).mkdir(exist_ok=True)
            (run / framework / filename).write_bytes(pdb)
            hashes[framework] = hashlib.sha256(pdb).hexdigest().upper()
    return hashes


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", required=True)
    parser.add_argument("--package", required=True, type=Path)
    parser.add_argument("--symbols", required=True, type=Path)
    args = parser.parse_args()
    version = validate_version(args.version)
    root = ROOT / "artifacts/published"
    root.mkdir(parents=True, exist_ok=True)
    run = Path(tempfile.mkdtemp(prefix="run.", dir=root))
    print("Public consumer evidence: " + str(run), flush=True)
    with zipfile.ZipFile(args.package) as archive:
        metadata = ET.fromstring(archive.read("ZkLink.nuspec")).find("{*}metadata")
        if metadata.findtext("{*}version") != version:
            raise ValueError("Public verification version mismatch")
        revision = metadata.find("{*}repository").attrib["commit"]

    def command(name, arguments, environment=None):
        with (run / (name + ".log")).open("w") as output:
            subprocess.run(arguments, cwd=ROOT, env=environment, stdout=output,
                           stderr=subprocess.STDOUT, check=True, timeout=COMMAND_GUARD_SECONDS)

    command("inspector-restore", ["dotnet", "restore", "tests/ZkLink.PackageValidation", "--locked-mode"])
    command("inspector-build", ["dotnet", "build", "tests/ZkLink.PackageValidation", "-c", "Release", "--no-restore"])
    inspector = ROOT / "tests/ZkLink.PackageValidation/bin/Release/net10.0/ZkLink.PackageValidation.dll"
    report = run / "expected.json"
    command("expected-package", ["dotnet", str(inspector), "package", str(args.package.resolve()), str(args.symbols.resolve()), version, revision, str(report)])
    expected = json.loads(report.read_text())
    published = run / ("ZkLink." + version + ".nupkg")
    published.write_bytes(download("https://api.nuget.org/v3-flatcontainer/zklink/" + version + "/zklink." + version + ".nupkg"))
    # Repository signing changes the archive identity. Compare every original
    # payload entry, including the assembly, documentation and package metadata.
    with zipfile.ZipFile(args.package) as original, zipfile.ZipFile(published) as public:
        for entry in original.infolist():
            if not entry.is_dir() and entry.filename != ".signature.p7s":
                if public.read(entry.filename) != original.read(entry.filename):
                    raise ValueError("Published package payload differs from the qualified candidate")

    consumer = run / "consumer"
    consumer.mkdir()
    for source in (ROOT / "tests/ZkLink.PackageConsumer").iterdir():
        if source.suffix in {".cs", ".csproj"}:
            shutil.copy2(source, consumer / source.name)
    samples = consumer / "Samples"
    samples.mkdir()
    for source in (ROOT / "samples/ZkLink.Samples.Basic").glob("*.cs"):
        if source.name != "Program.cs":
            shutil.copy2(source, samples / source.name)
    (consumer / "Directory.Build.props").write_text("<Project />\n")
    config = consumer / "NuGet.Config"
    config.write_text('<configuration><packageSources><clear/><add key="public" value="' + PUBLIC_SOURCE + '"/></packageSources></configuration>\n')
    environment = dict(os.environ, NUGET_PACKAGES=str(run / "package-cache"))
    properties = ["-p:ZkLinkPackageVersion=" + version, "-p:ZkLinkVerifyAllFrameworks=true"]
    command("public-only-restore", ["dotnet", "restore", str(consumer), "--configfile", str(config),
                                    "--no-http-cache", *properties], environment)
    origin = json.loads((run / "package-cache/zklink" / version / ".nupkg.metadata").read_text())
    if origin["source"].rstrip("/") != PUBLIC_SOURCE:
        raise ValueError("Fresh consumer did not use the public package feed")
    command("public-consumer-build", ["dotnet", "build", str(consumer), "-c", "Release", "--no-restore", *properties], environment)
    for framework in FRAMEWORKS:
        binary = consumer / "bin/Release" / framework / "ZkLink.PackageConsumer.dll"
        environment["ZKLINK_PACKAGE_ASSEMBLY_SHA256"] = expected["assemblySha256"][framework]
        command(f"{framework}-consumer-assets", ["dotnet", str(inspector), "consumer",
                str(consumer / "obj/project.assets.json"), str(binary.with_name("ZkLink.dll")), str(report), framework])
        command(f"{framework}-consumer-identity", ["dotnet", str(binary), "--package-check"], environment)
    symbol_hashes = verify_indexed_symbols("ZkLink", args.symbols, expected["symbols"], run)
    (run / "public-result.json").write_text(json.dumps({"version": version, "passed": True,
        "published_package_sha256": sha256(published), "assembly_sha256": expected["assemblySha256"],
        "public_feed_verified": True, "public_symbols_sha256": symbol_hashes}, indent=2) + "\n")
    print("Public package consumer and indexed symbols: PASS")


if __name__ == "__main__":
    main()
