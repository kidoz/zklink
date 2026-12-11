"""Reject incomplete, mismatched or substituted coordinated release packages."""
import importlib.util
import json
from pathlib import Path
import unittest
from unittest.mock import patch
import zipfile

import aot_packages
import release_candidate

def load(name, path):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(path))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module

release = load("release_packages", "release-packages.py")
published = load("published_core", "verify-published-core.py")
fixtures = load("release_evidence_tests", "test-release-evidence.py")


class ReleasePackageTests(unittest.TestCase):
    def setUp(self):
        self.fixture = fixtures.ReleaseEvidenceTests()
        self.fixture.setUp()
        self.addCleanup(self.fixture.doCleanups)
        self.feed = self.fixture.feed
        for package_id, symbols in release.PACKAGES.items():
            self.package(package_id)
            if symbols:
                self.package(package_id, symbols=True)
        release_candidate.write_candidate(self.feed, "1.0.0", self.fixture.REVISION)

    def package(self, package_id, *, symbols=False, version="1.0.0", core_dependency="[1.0.0]", extra=None,
                frameworks=release.FRAMEWORKS, groups=None, di_dependencies=None, omit=(), ungrouped=False):
        di_dependencies = di_dependencies or release.DI_DEPENDENCIES
        sections = []
        for framework in frameworks if groups is None else groups:
            if package_id == "ZkLink.Extensions.DependencyInjection":
                sections.append(f'<group targetFramework="{framework}">' + "".join(
                    f'<dependency id="{identifier}" version="{core_dependency if identifier == "ZkLink" else "10.0.14"}"/>'
                    for identifier in sorted(di_dependencies[framework])) + "</group>")
            else:
                sections.append(f'<group targetFramework="{framework}"/>')
        if ungrouped:
            sections.append('<dependency id="Unexpected" version="1.0.0"/>')
        metadata = (f'<package><metadata><id>{package_id}</id><version>{version}</version><license>MIT</license>'
                    f'<repository url="{release.REPOSITORY}" commit="{self.fixture.REVISION}"/>'
                    f'<dependencies>{"".join(sections)}</dependencies></metadata></package>')
        suffix = ".snupkg" if symbols else ".nupkg"
        path = self.feed / (package_id + ".1.0.0" + suffix)
        with zipfile.ZipFile(path, "w") as archive:
            archive.writestr(package_id + ".nuspec", metadata)
            if symbols:
                for framework in frameworks:
                    archive.writestr(release.asset(package_id, framework, ".pdb"), framework.encode())
            else:
                for name in ["README.md", "LICENSE", "THIRD-PARTY-NOTICES.md"]:
                    archive.writestr(name, "synthetic fixture")
                if package_id == "ZkLink.Analyzers":
                    archive.writestr("analyzers/dotnet/cs/ZkLink.Analyzers.dll", b"synthetic analyzer")
                else:
                    for framework in frameworks:
                        for ending in [".dll", ".xml"]:
                            # `omit` leaves the newest framework incomplete.
                            if not (ending in omit and framework == frameworks[-1]):
                                archive.writestr(release.asset(package_id, framework, ending), b"synthetic asset")
                if extra:
                    archive.writestr(extra, b"unexpected asset")

    def alter(self, package_id, **options):
        """Rewrite one package and refresh the candidate identity that binds the core bytes."""
        self.package(package_id, **options)
        release_candidate.write_candidate(self.feed, "1.0.0", self.fixture.REVISION)

    def test_complete_set_has_three_packages_and_two_symbols(self):
        record = release.check_packages(self.feed, "1.0.0")
        self.assertEqual(len(record["files"]), 5)
        self.assertEqual(record["revision"], self.fixture.REVISION)

    def test_ungrouped_dependencies_cannot_bypass_package_rules(self):
        for package_id in release.PACKAGES:
            with self.subTest(package_id=package_id):
                options = {"groups": ()} if package_id == "ZkLink.Analyzers" else {}
                self.alter(package_id, ungrouped=True, **options)
                with self.assertRaisesRegex(ValueError, "Ungrouped DI dependency|no runtime package dependencies"):
                    release.check_packages(self.feed, "1.0.0")
                self.alter(package_id)

    def test_indexed_symbols_use_each_framework_key_and_checksum(self):
        reports = {framework: {"symbolServerKey": "key-" + framework, "pdbChecksumSha256": "hash-" + framework}
                   for framework in release.FRAMEWORKS}
        for package_id in ("ZkLink", aot_packages.DI_ID):
            symbols = self.feed / f"{package_id}.1.0.0.snupkg"
            with patch.object(published, "download", side_effect=[f.encode() for f in release.FRAMEWORKS]) as download:
                hashes = published.verify_indexed_symbols(package_id, symbols, reports, self.fixture.root)
                for framework in release.FRAMEWORKS:
                    download.assert_any_call(
                        f"{published.SYMBOL_SOURCE}/{package_id}.pdb/key-{framework}/{package_id}.pdb",
                        headers={"SymbolChecksumValidationSupported": "1", "SymbolChecksum": "SHA256:hash-" + framework})
                    path = self.fixture.root / framework / f"{package_id}.pdb"
                    self.assertEqual(hashes[framework], release_candidate.sha256(path))
            with patch.object(published, "download", return_value=b"net10.0"):
                with self.assertRaisesRegex(ValueError, "net11.0"):
                    published.verify_indexed_symbols(package_id, symbols, reports, self.fixture.root)

    def test_native_inputs_follow_restored_framework_and_rid_targets(self):
        package_id = aot_packages.DI_ID
        key = package_id + "/1.0.0"
        cache = self.fixture.root / "cache"
        expected = release.asset(package_id, "net11.0")
        installed = cache / key / expected
        installed.parent.mkdir(parents=True)
        installed.write_bytes(b"synthetic asset")
        reports = {package_id: {"assemblySha256": {"net11.0": release_candidate.sha256(installed)}}}
        targets = {target: {key: {"compile": {expected: {}}, "runtime": {expected: {}}}}
                   for target in ("net11.0", "net11.0/osx-arm64")}
        assets = {"libraries": {key: {"type": "package", "path": key}}, "targets": targets}

        def verify():
            aot_packages.verify_native_inputs(assets, cache, self.feed, "1.0.0", "net11.0", "osx-arm64", reports)

        verify()
        for target in targets.values():
            for kind, other in [("compile", expected.replace("lib/", "ref/")),
                                ("runtime", release.asset(package_id, "net10.0"))]:
                with patch.dict(target[key], {kind: {other: {}}}):
                    with self.assertRaisesRegex(ValueError, f"Unexpected {kind} asset"):
                        verify()
        installed.write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "differs from the candidate"):
            verify()

    def test_release_packages_require_every_framework_asset_set(self):
        # Every other package stays complete, so each rejection comes from the altered one.
        libraries = ["ZkLink", "ZkLink.Extensions.DependencyInjection"]
        for package_id in libraries:
            for options in [{"frameworks": ("net10.0",)}, {"omit": (".xml",)}]:
                with self.subTest(package_id=package_id, options=options):
                    for library in libraries:
                        self.package(library)
                    self.alter(package_id, **options)
                    with self.assertRaisesRegex(ValueError, "assets for net11.0"):
                        release.check_packages(self.feed, "1.0.0")
        self.alter("ZkLink", symbols=True, frameworks=("net10.0",))
        with self.assertRaisesRegex(ValueError, "Missing ZkLink symbol assets for net11.0"):
            release.check_packages(self.feed, "1.0.0")

    def test_di_dependencies_are_checked_per_framework(self):
        in_box = "Microsoft.Extensions.DependencyInjection.Abstractions"
        health_checks = "Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions"
        self.package("ZkLink.Extensions.DependencyInjection",
                     di_dependencies={"net10.0": release.DI_DEPENDENCIES["net10.0"], "net11.0": {in_box, "ZkLink"}})
        with self.assertRaisesRegex(ValueError, "Unexpected DI dependencies"):
            release.check_packages(self.feed, "1.0.0")
        self.package("ZkLink.Extensions.DependencyInjection",
                     di_dependencies={"net10.0": {"ZkLink"}, "net11.0": {"ZkLink", health_checks}})
        with self.assertRaisesRegex(ValueError, "Unexpected DI dependencies"):
            release.check_packages(self.feed, "1.0.0")
        self.package("ZkLink.Extensions.DependencyInjection", groups=("net10.0",))
        with self.assertRaisesRegex(ValueError, "Unexpected DI dependency groups"):
            release.check_packages(self.feed, "1.0.0")

    def test_published_packages_may_predate_the_net11_assets(self):
        legacy = {"ZkLink", "Microsoft.Extensions.DependencyInjection.Abstractions",
                  "Microsoft.Extensions.Hosting.Abstractions"}
        path = self.feed / "ZkLink.Extensions.DependencyInjection.1.0.0.nupkg"
        self.package("ZkLink.Extensions.DependencyInjection", version="1.0.3", core_dependency="1.0.3",
                     frameworks=("net10.0",), di_dependencies={"net10.0": legacy, "net11.0": set()})
        release.inspect_package(path, "ZkLink.Extensions.DependencyInjection", "1.0.3", self.fixture.REVISION,
                                published_legacy_di=True, frameworks=())
        core = self.feed / "ZkLink.1.0.0.nupkg"
        self.package("ZkLink", frameworks=("net10.0",))
        release.inspect_package(core, "ZkLink", "1.0.0", self.fixture.REVISION, frameworks=())
        with zipfile.ZipFile(core) as archive:
            self.assertEqual(release.compiler_input(archive.namelist(), "ZkLink", "net11.0"), "lib/net10.0/ZkLink.dll")

    def test_missing_or_extra_package_is_rejected(self):
        (self.feed / "unexpected.1.0.0.nupkg").write_bytes(b"extra")
        with self.assertRaisesRegex(ValueError, "exactly three"):
            release.check_packages(self.feed, "1.0.0")
        (self.feed / "unexpected.1.0.0.nupkg").unlink()
        (self.feed / "ZkLink.Analyzers.1.0.0.nupkg").unlink()
        with self.assertRaisesRegex(ValueError, "exactly three"):
            release.check_packages(self.feed, "1.0.0")

    def test_optional_package_version_mismatch_is_rejected(self):
        self.package("ZkLink.Analyzers", version="1.0.1")
        with self.assertRaisesRegex(ValueError, "version mismatch"):
            release.check_packages(self.feed, "1.0.0")

    def test_di_cannot_depend_on_an_older_core(self):
        self.package("ZkLink.Extensions.DependencyInjection", core_dependency="0.1.0")
        with self.assertRaisesRegex(ValueError, "different core version"):
            release.check_packages(self.feed, "1.0.0")

    def test_di_cannot_accept_a_newer_core(self):
        for core_range in ("1.0.0", "[1.0.0,)", "[1.0.0, 2.0.0)"):
            with self.subTest(core_range=core_range):
                self.package("ZkLink.Extensions.DependencyInjection", core_dependency=core_range)
                with self.assertRaisesRegex(ValueError, "different core version range"):
                    release.check_packages(self.feed, "1.0.0")

    def test_analyzers_cannot_ship_as_a_runtime_library(self):
        self.package("ZkLink.Analyzers", extra="lib/net10.0/ZkLink.Analyzers.dll")
        with self.assertRaisesRegex(ValueError, "analyzer assets"):
            release.check_packages(self.feed, "1.0.0")

    def test_substituted_optional_package_is_rejected(self):
        record = release.check_packages(self.feed, "1.0.0")
        manifest = self.feed / release.MANIFEST
        manifest.write_text(json.dumps(record))
        digest = release_candidate.sha256(manifest)
        self.assertEqual(record, release.verify_manifest(self.feed, digest))
        with zipfile.ZipFile(self.feed / "ZkLink.Analyzers.1.0.0.nupkg", "a") as archive:
            archive.writestr("extra.txt", "changed package")
        with self.assertRaisesRegex(ValueError, "identity mismatch"):
            release.verify_manifest(self.feed, digest)


if __name__ == "__main__":
    unittest.main()
