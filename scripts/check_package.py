#!/usr/bin/env python3
# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only
"""Inspect the app, its signed Windows App Runtime dependency and the portable ZIP."""

import argparse
import json
from io import BytesIO
from pathlib import Path
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import pefile  # type: ignore[import-untyped]
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src/TermOrganize.App"
PROJECT = ET.parse(APP / "TermOrganize.App.csproj")
APP_VERSION = PROJECT.findtext(".//Version", "")
VERSION = APP_VERSION + ".0"
MACHINE = {"x64": 0x8664, "arm64": 0xAA64}
NS = {
    "": "http://schemas.microsoft.com/appx/manifest/foundation/windows10",
    "uap": "http://schemas.microsoft.com/appx/manifest/uap/windows10",
}
LOGOS = {
    "StoreLogo.png": (50, 50),
    "Square44x44Logo.png": (44, 44),
    "Square150x150Logo.png": (150, 150),
    "Wide310x150Logo.png": (310, 150),
    "SplashScreen.png": (620, 300),
    "tray.png": (32, 32),
}
WINDOWS_SDK_NOTICES = (
    "Licenses/WindowsSDK-LICENSE.txt",
    "Licenses/CsWinRT-LICENSE.txt",
)
SOURCE_NOTICES = (
    "LICENSE",
    "NOTICE.md",
    "Licenses/HNotifyIcon-LICENSE.txt",
    "Licenses/lzfse-LICENSE.txt",
    "Licenses/PdfPig-LICENSE.txt",
    "Licenses/PdfPig-NOTICES.txt",
    *WINDOWS_SDK_NOTICES,
)
DOTNET_NOTICES = (
    "Licenses/dotnet-LICENSE.txt",
    "Licenses/dotnet-THIRD-PARTY-NOTICES.txt",
)
WINDOWS_APP_SDK_NOTICES = (
    "Licenses/WindowsAppSDK-license.txt",
    "Licenses/WindowsAppSDK-NOTICE.txt",
)
WEBVIEW2_NOTICES = (
    "Licenses/WebView2-LICENSE.txt",
    "Licenses/WebView2-NOTICE.txt",
)
WINDOWS_APP_SDK_ML_NOTICES = (
    "Licenses/WindowsAppSDK-ML-license.txt",
    "Licenses/WindowsAppSDK-ML-ThirdPartyNotices.txt",
)
WINDOWS_APP_SDK_WIDGETS_NOTICES = ("Licenses/WindowsAppSDK-Widgets-license.txt",)
SYSTEM_DRAWING_COMMON_NOTICES = (
    "Licenses/SystemDrawingCommon-LICENSE.txt",
    "Licenses/SystemDrawingCommon-THIRD-PARTY-NOTICES.txt",
)
TRANSITIVE_NOTICES = (
    WEBVIEW2_NOTICES + WINDOWS_APP_SDK_ML_NOTICES + WINDOWS_APP_SDK_WIDGETS_NOTICES + SYSTEM_DRAWING_COMMON_NOTICES
)
GENERATED_NOTICES = DOTNET_NOTICES + WINDOWS_APP_SDK_NOTICES + TRANSITIVE_NOTICES
H_NOTIFY_ICON_NOTICES = ("Licenses/HNotifyIcon-LICENSE.txt",)
PDFPIG_NOTICES = ("Licenses/PdfPig-LICENSE.txt", "Licenses/PdfPig-NOTICES.txt")
PROJECT_NOTICES = ("LICENSE", "NOTICE.md")
LIBRARY_NOTICES = {
    "H.GeneratedIcons.System.Drawing": H_NOTIFY_ICON_NOTICES,
    "H.NotifyIcon": H_NOTIFY_ICON_NOTICES,
    "H.NotifyIcon.WinUI": H_NOTIFY_ICON_NOTICES,
    "Microsoft.Web.WebView2": WEBVIEW2_NOTICES,
    "Microsoft.Web.WebView2.Core.Projection": WEBVIEW2_NOTICES,
    "Microsoft.Win32.SystemEvents": DOTNET_NOTICES,
    "Microsoft.WindowsAppSDK": WINDOWS_APP_SDK_NOTICES,
    "Microsoft.WindowsAppSDK.AI": WINDOWS_APP_SDK_NOTICES,
    "Microsoft.WindowsAppSDK.Foundation": WINDOWS_APP_SDK_NOTICES,
    "Microsoft.WindowsAppSDK.InteractiveExperiences": WINDOWS_APP_SDK_NOTICES,
    "Microsoft.WindowsAppSDK.ML": WINDOWS_APP_SDK_ML_NOTICES,
    "Microsoft.WindowsAppSDK.Widgets": WINDOWS_APP_SDK_NOTICES + WINDOWS_APP_SDK_WIDGETS_NOTICES,
    "Microsoft.WindowsAppSDK.WinUI": WINDOWS_APP_SDK_NOTICES,
    "PdfPig": PDFPIG_NOTICES,
    "System.Drawing.Common": SYSTEM_DRAWING_COMMON_NOTICES,
    "System.Numerics.Tensors": DOTNET_NOTICES,
    "TermOrganize.App": PROJECT_NOTICES,
    "TermOrganize.Core": PROJECT_NOTICES,
    "runtimepack.Microsoft.NETCore.App.Runtime.win-x64": DOTNET_NOTICES,
    "runtimepack.Microsoft.NETCore.App.Runtime.win-arm64": DOTNET_NOTICES,
    "runtimepack.Microsoft.Windows.SDK.NET.Ref": WINDOWS_SDK_NOTICES,
}


def expect(label, actual, expected):
    if actual != expected:
        raise ValueError(f"{label}: expected {expected!r}, found {actual!r}")


def element(root, path, **attributes):
    nodes = root.findall(path, NS)
    expect(f"number of {path} elements", len(nodes), 1)
    for key, value in attributes.items():
        expect(f"{path} {key}", nodes[0].get(key), value)
    return nodes[0]


def check_manifest(manifest, runtime, arch):
    element(
        manifest,
        "Identity",
        Name="TermOrganize",
        Publisher="CN=Term Organize",
        Version=VERSION,
        ProcessorArchitecture=arch,
    )
    expect("display name", manifest.findtext("Properties/DisplayName", namespaces=NS), "Term Organize")
    expect(
        "publisher name",
        manifest.findtext("Properties/PublisherDisplayName", namespaces=NS),
        "Term Organize contributors",
    )
    expect("store logo", manifest.findtext("Properties/Logo", namespaces=NS), r"Assets\StoreLogo.png")
    element(
        manifest,
        "Dependencies/TargetDeviceFamily",
        Name="Windows.Desktop",
        MinVersion=PROJECT.findtext(".//TargetPlatformMinVersion"),
    )
    app = element(
        manifest,
        "Applications/Application",
        Id="App",
        Executable="TermOrganize.App.exe",
        EntryPoint="Windows.FullTrustApplication",
    )
    visual = element(
        app,
        "uap:VisualElements",
        DisplayName="Term Organize",
        Square44x44Logo=r"Assets\Square44x44Logo.png",
        Square150x150Logo=r"Assets\Square150x150Logo.png",
        Description=PROJECT.findtext(".//Description"),
    )
    description = visual.get("Description", "")
    if (
        not description.startswith("Unofficial ")
        or "Not affiliated with Northeastern University or Sandbox." not in description
    ):
        raise ValueError("Missing unofficial status or non-affiliation notice")
    element(visual, "uap:DefaultTile", Wide310x150Logo=r"Assets\Wide310x150Logo.png")
    element(visual, "uap:SplashScreen", Image=r"Assets\SplashScreen.png")
    logo = element(app, ".//uap:FileTypeAssociation/uap:Logo")
    expect("file association logo", logo.text, r"Assets\Square44x44Logo.png")
    for icon in app.findall(".//Icon", NS) + app.findall(".//Screenshot", NS):
        if icon.get("Path") not in {f"Assets\\{name}" for name in LOGOS}:
            raise ValueError(f"Missing widget artwork: {icon.get('Path')}")

    dependency = element(manifest, "Dependencies/PackageDependency", Name="Microsoft.WindowsAppRuntime.1.8")
    identity = element(
        runtime,
        "Identity",
        Name=dependency.attrib["Name"],
        Publisher=dependency.attrib["Publisher"],
        ProcessorArchitecture=arch,
    )
    if tuple(map(int, identity.attrib["Version"].split("."))) < tuple(
        map(int, dependency.attrib["MinVersion"].split("."))
    ):
        raise ValueError("Windows App Runtime is older than the declared minimum")


def check_image(data, label):
    with Image.open(BytesIO(data), formats=["PNG"]) as image:
        rgba = image.convert("RGBA")
        # Ignore transparent padding when rejecting solid color placeholders.
        colors = {
            pixel[:3] for pixel in rgba.get_flattened_data() if isinstance(pixel, tuple) and pixel[3] == 255
        }
        if len(colors) < 2:
            raise ValueError(f"{label} has no visible artwork")
        return image.size


def check_exe(data, arch):
    with pefile.PE(data=data, fast_load=True) as exe:
        expect("executable machine", exe.FILE_HEADER.Machine, MACHINE[arch])
        exe.parse_data_directories([pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_RESOURCE"]])
        strings = next(
            table.entries
            for group in exe.FileInfo
            for entry in group
            if entry.Key == b"StringFileInfo"
            for table in entry.StringTable
        )
        for key, value in {
            "FileDescription": "Term Organize",
            "ProductName": "Term Organize",
            "CompanyName": "Term Organize contributors",
            "FileVersion": VERSION,
            "Comments": PROJECT.findtext(".//Description"),
            "LegalCopyright": PROJECT.findtext(".//Copyright"),
        }.items():
            expect(key, strings[key.encode()].decode(), value)
        resources = {}
        for group in exe.DIRECTORY_ENTRY_RESOURCE.entries:
            entries = []
            for item in group.directory.entries:
                resource = item.directory.entries[0].data.struct
                entries.append(exe.get_data(resource.OffsetToData, resource.Size))
            resources[group.id] = entries

    win32 = ET.fromstring(resources[pefile.RESOURCE_TYPE["RT_MANIFEST"]][0])
    element(
        win32, "{urn:schemas-microsoft-com:asm.v1}assemblyIdentity", name="TermOrganize.App", version=VERSION
    )
    icons = resources[pefile.RESOURCE_TYPE["RT_ICON"]]
    ico = (APP / "Assets/TermOrganize.ico").read_bytes()
    for icon in icons:
        if icon not in ico:
            raise ValueError("Executable icon differs from TermOrganize.ico")
    sizes = {check_image(icon, "executable icon") for icon in icons}
    if not {(16, 16), (32, 32), (48, 48), (256, 256)} <= sizes or not resources.get(
        pefile.RESOURCE_TYPE["RT_GROUP_ICON"]
    ):
        raise ValueError(f"Incomplete executable icon: {sorted(sizes)}")


def require_files(package, *names):
    for name in names:
        if name not in package.namelist() or not package.getinfo(name).file_size:
            raise ValueError(f"{package.filename}: missing or empty {name}")


def check_dependency_notices(package):
    require_files(package, "TermOrganize.App.deps.json")
    deps = json.loads(package.read("TermOrganize.App.deps.json"))
    libraries = deps.get("libraries")
    if not isinstance(libraries, dict) or not libraries:
        raise ValueError("TermOrganize.App.deps.json has no libraries to check")
    names = {library: library.rsplit("/", 1)[0] for library in libraries}
    unknown = sorted(library for library, name in names.items() if name not in LIBRARY_NOTICES)
    if unknown:
        raise ValueError(f"No reviewed notice set for deps.json libraries: {', '.join(unknown)}")
    for name in names.values():
        require_files(package, *LIBRARY_NOTICES[name])


def check_payload(package, arch):
    for name in package.namelist():
        if name.lower().endswith(
            (".pfx", ".p12", ".snk", ".key", ".cer", ".crt", ".pem", ".jks", ".keystore")
        ):
            raise ValueError(f"Unexpected key file in {package.filename}: {name}")
    require_files(
        package,
        "TermOrganize.App.exe",
        "TermOrganize.App.dll",
        "TermOrganize.Core.dll",
        "resources.pri",
        "coreclr.dll",
        "hostfxr.dll",
        "System.Private.CoreLib.dll",
        *GENERATED_NOTICES,
    )
    config = json.loads(package.read("TermOrganize.App.runtimeconfig.json"))
    if not any(
        f["name"] == "Microsoft.NETCore.App" for f in config["runtimeOptions"].get("includedFrameworks", [])
    ):
        raise ValueError("The package must include the .NET runtime")
    for name in SOURCE_NOTICES:
        require_files(package, name)
        source = (APP if name.startswith("Licenses/") else ROOT) / name
        if package.read(name).replace(b"\r\n", b"\n") != source.read_bytes().replace(b"\r\n", b"\n"):
            raise ValueError(f"{name} differs from the repository copy")
    check_dependency_notices(package)
    for name, size in LOGOS.items():
        data = package.read("Assets/" + name)
        expect(name, check_image(data, name), size)
        if data != (APP / "Assets" / name).read_bytes():
            raise ValueError(f"{name} differs from the repository artwork")
    check_exe(package.read("TermOrganize.App.exe"), arch)


def check_msix_files(package, *, unsigned=False):
    require_files(package, "AppxManifest.xml", "AppxBlockMap.xml")
    if unsigned:
        if "AppxSignature.p7x" in package.namelist():
            raise ValueError("Expected an unsigned app MSIX")
    else:
        require_files(package, "AppxSignature.p7x")


def check_packages(msix, runtime, portable, arch, *, unsigned=False):
    with ZipFile(msix) as app, ZipFile(runtime) as framework, ZipFile(portable) as folder:
        check_msix_files(app, unsigned=unsigned)
        check_msix_files(framework)
        manifest = ET.fromstring(app.read("AppxManifest.xml"))
        check_manifest(manifest, ET.fromstring(framework.read("AppxManifest.xml")), arch)
        for path in manifest.findall("Extensions/Extension/InProcessServer/Path", NS):
            require_files(app, path.text)
        require_files(folder, "App.xbf", "MainWindow.xbf", "Microsoft.WindowsAppRuntime.dll")
        for package in (app, folder):
            check_payload(package, arch)
            print(f"Verified {package.filename} ({arch}, {VERSION})")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("arch", choices=MACHINE)
    parser.add_argument("directory", type=Path, help="Installer folder for one architecture")
    parser.add_argument("--unsigned", action="store_true", help="Require an unsigned app MSIX")
    args = parser.parse_args()

    def single(pattern):
        files = list(args.directory.glob(pattern))
        expect(f"number of {pattern} files", len(files), 1)
        return files[0]

    check_packages(
        single(f"TermOrganize-*-win-{args.arch}.msix"),
        single(f"Microsoft.WindowsAppRuntime*-win-{args.arch}.msix"),
        single(f"TermOrganize*-win-{args.arch}.zip"),
        args.arch,
        unsigned=args.unsigned,
    )
