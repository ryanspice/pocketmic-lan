#!/usr/bin/env python3
"""Verify the packaged Apple app carries its declared locale resources."""

from __future__ import annotations

import argparse
import json
import plistlib
import re
import sys
from xml.parsers.expat import ExpatError
from pathlib import Path

EXPECTED_LOCALIZATIONS = {"en-US", "ckb", "ku-Latn"}
CATALOG_PATH = Path(__file__).resolve().parent / "apple" / "Localizable.xcstrings"


def read_strings(path: Path) -> dict[str, object]:
    data = path.read_bytes()
    try:
        strings = plistlib.loads(data)
        if isinstance(strings, dict):
            return strings
    except (plistlib.InvalidFileException, ExpatError, ValueError):
        pass

    try:
        text = data.decode("utf-8-sig")
    except UnicodeDecodeError:
        text = data.decode("utf-16")

    if text.lstrip().startswith("<?xml"):
        normalized = re.sub(
            r'(?i)(<\?xml[^>]*encoding\s*=\s*["\'])[^"\']+(["\'])',
            r"\1UTF-8\2",
            text,
            count=1,
        )
        try:
            strings = plistlib.loads(normalized.encode("utf-8"))
            if isinstance(strings, dict):
                return strings
        except (plistlib.InvalidFileException, ExpatError, ValueError):
            pass

    entries = re.findall(r'^\s*("(?:\\.|[^"\\])*")\s*=\s*("(?:\\.|[^"\\])*")\s*;\s*$', text, re.MULTILINE)
    if entries:
        return {json.loads(key): json.loads(value) for key, value in entries}
    raise ValueError("file is not a binary/XML property list or a strings key/value catalog")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("bundle", type=Path, help="Path to a built .app bundle")
    parser.add_argument("--platform", choices=("ios", "macos"), required=True)
    args = parser.parse_args()

    try:
        expected_keys = set(json.loads(CATALOG_PATH.read_text(encoding="utf-8"))["strings"])
        if not expected_keys:
            raise ValueError("UI catalog contains no strings")
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Cannot read source UI catalog: {error}", file=sys.stderr)
        return 1

    info_path = args.bundle / "Contents" / "Info.plist"
    if not info_path.is_file():
        info_path = args.bundle / "Info.plist"
    try:
        info = plistlib.loads(info_path.read_bytes())
    except (OSError, plistlib.InvalidFileException) as error:
        print(f"Cannot read app Info.plist at {info_path}: {error}", file=sys.stderr)
        return 1

    region = info.get("CFBundleDevelopmentRegion")
    if region != "en-CA":
        print(f"Expected CFBundleDevelopmentRegion en-CA, found {region!r}.", file=sys.stderr)
        return 1

    errors: list[str] = []
    required_info_keys = {"NSLocalNetworkUsageDescription"}
    if args.platform == "ios":
        required_info_keys.add("NSMicrophoneUsageDescription")
    resources = args.bundle / "Contents" / "Resources"
    if not resources.is_dir():
        resources = args.bundle
    for locale in sorted(EXPECTED_LOCALIZATIONS):
        strings_path = resources / f"{locale}.lproj" / "Localizable.strings"
        try:
            strings = read_strings(strings_path)
        except (OSError, UnicodeDecodeError, ValueError, plistlib.InvalidFileException) as error:
            errors.append(f"Cannot read {locale} resources: {error}")
            continue
        missing = expected_keys - strings.keys()
        unexpected = strings.keys() - expected_keys
        if missing:
            errors.append(f"{locale} is missing source catalog keys: {', '.join(sorted(missing))}.")
        if unexpected:
            errors.append(f"{locale} has unexpected UI keys: {', '.join(sorted(unexpected))}.")
        for key, value in strings.items():
            if not isinstance(value, str) or not value.strip():
                errors.append(f"{locale} UI string {key!r} must be nonempty text.")
        info_strings_path = resources / f"{locale}.lproj" / "InfoPlist.strings"
        try:
            info_strings = read_strings(info_strings_path)
        except (OSError, UnicodeDecodeError, ValueError, plistlib.InvalidFileException) as error:
            errors.append(f"Cannot read {locale} purpose strings: {error}")
            continue
        for key in sorted(required_info_keys):
            value = info_strings.get(key)
            if not isinstance(value, str) or not value.strip():
                errors.append(f"{locale} InfoPlist.strings is missing nonempty {key}.")

    if errors:
        print("Apple app bundle localization validation failed:", file=sys.stderr)
        for error in errors:
            print(f"- {error}", file=sys.stderr)
        return 1

    print(
        f"Apple {args.platform} app bundle localization passed: en-CA default, {len(expected_keys)} UI strings, and localized purpose strings for en-US, ckb, and ku-Latn."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
