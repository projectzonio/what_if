import hashlib, json, tempfile, unittest, zipfile
from contextlib import redirect_stdout
from io import StringIO
from pathlib import Path
from assetlib.core import archive_report, duplicates, main, package_report, safe_member

class AssetLibTests(unittest.TestCase):
    def test_duplicate_sha(self):
        with tempfile.TemporaryDirectory() as d:
            p=Path(d); (p/"a").write_bytes(b"x"); (p/"b").write_bytes(b"x")
            self.assertEqual(duplicates(p)["exact_duplicates"][0]["sha256"],hashlib.sha256(b"x").hexdigest())
    def test_archive_ok_and_corrupt(self):
        with tempfile.TemporaryDirectory() as d:
            p=Path(d)/"ok.zip"
            with zipfile.ZipFile(p,"w") as z: z.writestr("safe/a.txt","ok")
            self.assertFalse(archive_report(p)["errors"])
            bad=Path(d)/"bad.zip"; bad.write_bytes(b"broken")
            self.assertTrue(archive_report(bad)["errors"])
    def test_traversal(self):
        self.assertFalse(safe_member("../evil")); self.assertFalse(safe_member("C:\\\\evil")); self.assertTrue(safe_member("folder/a"))
    def test_package_checks(self):
        with tempfile.TemporaryDirectory() as d:
            p=Path(d); (p/"a").write_bytes(b"actual"); (p/"extra").write_bytes(b"extra")
            (p/"package-manifest.json").write_text(json.dumps({"files":[{"path":"a","sha256":"0"*64},{"path":"missing","sha256":"0"*64}]}))
            codes={x["code"] for x in package_report(p)["errors"]}
            self.assertTrue({"CHECKSUM_MISMATCH","PACKAGE_FILE_MISSING","UNEXPECTED_FILE"}<=codes)

    def test_validate_registry_uses_envelope_and_asset_schema_by_default(self):
        scratch = Path("artifacts/tmp")
        scratch.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=scratch) as directory:
            registry = Path(directory) / "registry.json"
            envelope = {"schema_version": "1.0.0", "updated_at": "2026-11-21T00:00:00Z"}
            for assets, expected_exit, expected_path in [
                ([], 0, None),
                ([{"asset_id": "test-asset", "status": "approved"}], 1, "assets/0"),
                ([None], 1, "assets/0"),
                ({}, 1, "assets"),
            ]:
                with self.subTest(assets=assets):
                    registry.write_text(json.dumps({**envelope, "assets": assets}), encoding="utf-8")
                    output = StringIO()
                    with redirect_stdout(output):
                        result = main(["validate-registry", "--registry", str(registry)])
                    self.assertEqual(result, expected_exit)
                    report = json.loads(output.getvalue())
                    paths = {error["path"] for error in report["errors"] if error["code"] == "SCHEMA_VALIDATION"}
                    self.assertEqual(paths, {expected_path} if expected_path else set())

if __name__=="__main__": unittest.main()
