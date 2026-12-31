# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import json
import unittest
from io import BytesIO
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import check_package as package
from PIL import Image


class ManifestTests(unittest.TestCase):
    def test_release_versions_match_across_projects_and_manifests(self):
        self.assertRegex(package.APP_VERSION, r"^\d+\.\d+\.\d+$")
        for project in (package.ROOT / "src").glob("*/*.csproj"):
            self.assertEqual(package.APP_VERSION, ET.parse(project).findtext(".//Version"), project)
        win32 = ET.parse(package.APP / "app.manifest")
        identity = package.element(win32, "{urn:schemas-microsoft-com:asm.v1}assemblyIdentity")
        self.assertEqual(package.VERSION, identity.get("version"))
        self.assertEqual(package.VERSION, self.identity.get("Version"))

    def test_unsigned_mode_is_explicit_and_rejects_pre_signed_input(self):
        with ZipFile(BytesIO(), "w") as archive:
            archive.writestr("AppxManifest.xml", "fixture")
            archive.writestr("AppxBlockMap.xml", "fixture")
            package.check_msix_files(archive, unsigned=True)
            with self.assertRaisesRegex(ValueError, "AppxSignature"):
                package.check_msix_files(archive)
            archive.writestr("AppxSignature.p7x", "fixture")
            package.check_msix_files(archive)
            with self.assertRaisesRegex(ValueError, "unsigned"):
                package.check_msix_files(archive, unsigned=True)

    def setUp(self):
        self.manifest = ET.parse(package.APP / "Package.appxmanifest").getroot()
        self.identity = package.element(self.manifest, "Identity")
        self.identity.set("ProcessorArchitecture", "x64")
        app = package.element(self.manifest, "Applications/Application")
        app.set("Executable", "TermOrganize.App.exe")
        app.set("EntryPoint", "Windows.FullTrustApplication")
        self.visual = package.element(app, "uap:VisualElements")
        # MSBuild adds this framework dependency and resolves the executable tokens.
        namespace = package.NS[""]
        dependencies = package.element(self.manifest, "Dependencies")
        ET.SubElement(
            dependencies,
            f"{{{namespace}}}PackageDependency",
            Name="Microsoft.WindowsAppRuntime.1.8",
            Publisher="CN=Microsoft",
            MinVersion="8.10.0.0",
        )
        self.runtime = ET.fromstring(f'<Package xmlns="{namespace}"/>')
        self.framework = ET.SubElement(
            self.runtime,
            f"{{{namespace}}}Identity",
            Name="Microsoft.WindowsAppRuntime.1.8",
            Publisher="CN=Microsoft",
            Version="8.11.0.0",
            ProcessorArchitecture="x64",
        )

    def dependency_archive(self, libraries, omit=()):
        stream = BytesIO()
        notices = {notice for group in package.LIBRARY_NOTICES.values() for notice in group}
        with ZipFile(stream, "w") as archive:
            archive.writestr("TermOrganize.App.deps.json", json.dumps({"libraries": libraries}))
            for name in sorted(notices - set(omit)):
                archive.writestr(name, b"notice")
        return ZipFile(stream)

    def test_source_identity_and_assets(self):
        package.check_manifest(self.manifest, self.runtime, "x64")
        for name, size in package.LOGOS.items():
            data = (package.APP / "Assets" / name).read_bytes()
            self.assertEqual(size, package.check_image(data, name))

    def test_license_and_notice_match_the_windows_distribution(self):
        license_text = (package.ROOT / "LICENSE").read_text(encoding="utf-8")
        self.assertIn("GNU AFFERO GENERAL PUBLIC LICENSE", license_text)
        self.assertEqual(
            license_text, (package.ROOT / "src/TermOrganize.Core/LICENSE.txt").read_text(encoding="utf-8")
        )
        notice = " ".join((package.ROOT / "NOTICE.md").read_text(encoding="utf-8").split())
        self.assertIn("AGPL-3.0-only", notice)
        self.assertIn("https://github.com/AlexmChadwick/term-organize-windows", notice)
        self.assertIn("Sandbox at Northeastern University and the SearchNEU contributors", notice)
        self.assertIn(
            "not affiliated with, endorsed by, or sponsored by Northeastern University or Sandbox", notice
        )

    def test_rejects_identity_branding_and_runtime_drift(self):
        for node, key, value in (
            (self.identity, "Name", "Other"),
            (self.identity, "Publisher", "CN=Other"),
            (self.identity, "Version", "0.1.0.0"),
            (self.identity, "ProcessorArchitecture", "arm64"),
            (self.visual, "Description", "Course search"),
            (self.visual, "Square44x44Logo", "missing.png"),
            (self.framework, "Version", "8.9.0.0"),
            (self.framework, "ProcessorArchitecture", "arm64"),
            (self.framework, "Publisher", "CN=Other"),
        ):
            with self.subTest(key=key, value=value):
                original = node.attrib[key]
                node.set(key, value)
                with self.assertRaises(ValueError):
                    package.check_manifest(self.manifest, self.runtime, "x64")
                node.set(key, original)

    def test_rejects_placeholder_artwork(self):
        for color in ((200, 16, 46, 255), (0, 0, 0, 0)):
            png = BytesIO()
            Image.new("RGBA", (44, 44), color).save(png, format="PNG")
            with self.assertRaisesRegex(ValueError, "no visible artwork"):
                package.check_image(png.getvalue(), "logo")

    def test_dependency_notices_cover_every_mapped_library(self):
        libraries = {f"{name}/1.0.0": {"type": "package"} for name in package.LIBRARY_NOTICES}
        with self.dependency_archive(libraries) as archive:
            package.check_dependency_notices(archive)

    def test_dependency_notices_reject_substitute_licenses(self):
        # Keep the .NET and Windows App SDK notices in every archive.
        cases = (
            ("System.Drawing.Common/9.0.1", "SystemDrawingCommon-LICENSE.txt"),
            ("System.Drawing.Common/9.0.1", "SystemDrawingCommon-THIRD-PARTY-NOTICES.txt"),
            ("Microsoft.WindowsAppSDK.Widgets/1.8.251231004", "WindowsAppSDK-Widgets-license.txt"),
            ("runtimepack.Microsoft.Windows.SDK.NET.Ref/10.0.19041.57", "WindowsSDK-LICENSE.txt"),
            ("runtimepack.Microsoft.Windows.SDK.NET.Ref/10.0.19041.57", "CsWinRT-LICENSE.txt"),
        )
        for library, filename in cases:
            omitted = f"Licenses/{filename}"
            runtime = library.startswith("runtimepack.")
            libraries = {library: {"type": "runtimepack" if runtime else "package"}}
            with self.subTest(omitted=omitted), self.dependency_archive(libraries, {omitted}) as archive:
                with self.assertRaisesRegex(ValueError, omitted):
                    package.check_dependency_notices(archive)
                self.assertIn(omitted, package.SOURCE_NOTICES if runtime else package.TRANSITIVE_NOTICES)

    def test_dependency_notices_reject_a_new_transitive_library(self):
        libraries = {
            "Microsoft.Web.WebView2/1.0.0": {"type": "package"},
            "New.Transitive/2.0.0": {"type": "package"},
        }
        with self.dependency_archive(libraries) as archive, self.assertRaisesRegex(ValueError, "New.Transitive"):
            package.check_dependency_notices(archive)

    def test_dependency_notices_reject_each_missing_transitive_notice(self):
        libraries = {
            "Microsoft.Web.WebView2/1.0.0": {"type": "package"},
            "Microsoft.WindowsAppSDK.ML/1.0.0": {"type": "package"},
            "Microsoft.WindowsAppSDK.Widgets/1.8.251231004": {"type": "package"},
            "System.Drawing.Common/9.0.1": {"type": "package"},
        }
        for omitted in package.TRANSITIVE_NOTICES:
            with (
                self.subTest(omitted=omitted),
                self.dependency_archive(libraries, {omitted}) as archive,
                self.assertRaisesRegex(ValueError, omitted),
            ):
                package.check_dependency_notices(archive)

    def test_dependency_notices_require_the_deps_file(self):
        with ZipFile(BytesIO(), "w") as archive, self.assertRaisesRegex(ValueError, "TermOrganize.App.deps.json"):
            package.check_dependency_notices(archive)

    def payload_archive(self, libraries):
        stream = BytesIO()
        with ZipFile(stream, "w") as archive:
            for name in (
                "TermOrganize.App.exe",
                "TermOrganize.App.dll",
                "TermOrganize.Core.dll",
                "resources.pri",
                "coreclr.dll",
                "hostfxr.dll",
                "System.Private.CoreLib.dll",
                *package.GENERATED_NOTICES,
            ):
                archive.writestr(name, b"payload")
            archive.writestr(
                "TermOrganize.App.runtimeconfig.json",
                json.dumps({"runtimeOptions": {"includedFrameworks": [{"name": "Microsoft.NETCore.App"}]}}),
            )
            for name in package.SOURCE_NOTICES:
                source = (package.APP if name.startswith("Licenses/") else package.ROOT) / name
                archive.writestr(name, source.read_bytes())
            archive.writestr("TermOrganize.App.deps.json", json.dumps({"libraries": libraries}))
        return ZipFile(stream)

    def test_check_payload_rejects_an_unknown_deps_library(self):
        libraries = {"New.Transitive/2.0.0": {"type": "package"}}
        with (
            self.payload_archive(libraries) as archive,
            self.assertRaisesRegex(ValueError, "No reviewed notice set"),
        ):
            package.check_payload(archive, "x64")

    def test_transitive_notices_are_resolved_from_restored_assets(self):
        project = ET.parse(package.APP / "TermOrganize.App.csproj").getroot()
        target = next(node for node in project.findall("Target") if node.get("Name") == "IncludeTransitiveNotices")
        self.assertIn("ResolvePackageAssets", target.get("DependsOnTargets", ""))
        task = target.find("ResolvePackageDependencies")
        assert task is not None
        self.assertEqual(task.get("ProjectAssetsFile"), "$(ProjectAssetsFile)")
        output = task.find("Output")
        assert output is not None
        self.assertEqual(output.get("TaskParameter"), "FileDefinitions")
        names = {node.text for node in target.findall(".//NoticeName")}
        self.assertEqual(names, {name.rsplit("/", 1)[1] for name in package.TRANSITIVE_NOTICES})
        required = target.findall(".//_MissingTransitiveNotice[@Include]")
        self.assertEqual(names, {name for node in required for name in node.attrib["Include"].split(";")})
        self.assertGreaterEqual(len(target.findall("Error")), 2)

    def test_license_resource_names_have_no_dotted_qualifiers(self):
        for source in (package.APP / "Licenses").glob("*.txt"):
            with self.subTest(source=source.name):
                self.assertEqual(source.name.count("."), 1)
        self.assertIn("Licenses/HNotifyIcon-LICENSE.txt", package.SOURCE_NOTICES)

    def test_release_comment_names_the_windows_app_runtime_framework(self):
        workflow = (package.ROOT / ".github/workflows/release.yml").read_text(encoding="utf-8")
        self.assertIn("The MSIX depends on the Windows App Runtime", workflow)
        self.assertIn("framework package, so a clean machine needs the copy", workflow)
        self.assertNotIn("The MSIX is framework-dependent", workflow)

    def test_rejects_missing_or_empty_notices_and_private_keys(self):
        with ZipFile(BytesIO(), "w") as archive:
            archive.writestr("LICENSE", b"")
            for name in ("NOTICE.md", "LICENSE"):
                with self.assertRaisesRegex(ValueError, name):
                    package.require_files(archive, name)
            archive.writestr("nested/test.PFX", b"fixture")
            with self.assertRaisesRegex(ValueError, "key file"):
                package.check_payload(archive, "x64")
