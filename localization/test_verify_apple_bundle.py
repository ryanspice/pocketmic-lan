"""Regression checks for matching built Apple bundles to the shared source catalog."""

import contextlib
import io
import json
import plistlib
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import verify_apple_bundle as verifier


class AppleBundleTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.catalog = json.loads(verifier.CATALOG_PATH.read_text(encoding="utf-8"))

    def bundle(self, platform, keys=None):
        app = self.root / f"{platform}.app"
        contents = app / "Contents" if platform == "macos" else app
        resources = contents / "Resources" if platform == "macos" else app
        resources.mkdir(parents=True, exist_ok=True)
        (contents / "Info.plist").write_bytes(plistlib.dumps({"CFBundleDevelopmentRegion": "en-CA"}))
        strings = {key: key for key in (keys if keys is not None else self.catalog["strings"])}
        for locale in verifier.EXPECTED_LOCALIZATIONS:
            localized = resources / f"{locale}.lproj"
            localized.mkdir(exist_ok=True)
            (localized / "Localizable.strings").write_bytes(plistlib.dumps(strings, fmt=plistlib.FMT_BINARY))
            (localized / "InfoPlist.strings").write_bytes(plistlib.dumps({
                "NSLocalNetworkUsageDescription": "Local network purpose",
                "NSMicrophoneUsageDescription": "Microphone purpose",
            }))
        return app, resources

    def check(self, platform, app):
        output = io.StringIO()
        with patch("sys.argv", ["verify_apple_bundle.py", "--platform", platform, str(app)]), \
                contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            result = verifier.main()
        return result, output.getvalue()

    def test_complete_ios_and_mac_bundles_match_current_catalog(self):
        for platform in ("ios", "macos"):
            with self.subTest(platform=platform):
                app, _ = self.bundle(platform)
                result, output = self.check(platform, app)
                self.assertEqual(result, 0, output)
                self.assertIn(f"{len(self.catalog['strings'])} UI strings", output)

    def test_same_count_with_wrong_key_is_rejected(self):
        keys = set(self.catalog["strings"])
        keys.remove(next(iter(keys)))
        keys.add("Unexpected replacement key")
        app, _ = self.bundle("macos", keys)
        result, output = self.check("macos", app)
        self.assertEqual(result, 1)
        self.assertIn("missing source catalog keys", output)
        self.assertIn("unexpected UI keys", output)

    def test_added_catalog_key_does_not_need_a_verifier_count_edit(self):
        self.catalog["strings"]["Future diagnostic"] = {}
        catalog_path = self.root / "Localizable.xcstrings"
        catalog_path.write_text(json.dumps(self.catalog), encoding="utf-8")
        app, _ = self.bundle("ios")
        with patch.object(verifier, "CATALOG_PATH", catalog_path):
            result, output = self.check("ios", app)
        self.assertEqual(result, 0, output)

    def test_empty_packaged_ui_value_is_rejected(self):
        app, resources = self.bundle("ios")
        path = resources / "en-US.lproj" / "Localizable.strings"
        strings = plistlib.loads(path.read_bytes())
        strings[next(iter(strings))] = " "
        path.write_bytes(plistlib.dumps(strings))
        result, output = self.check("ios", app)
        self.assertEqual(result, 1)
        self.assertIn("must be nonempty text", output)


if __name__ == "__main__":
    unittest.main()
