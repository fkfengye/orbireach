import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

spec = importlib.util.spec_from_file_location("runtime_manifest", Path(__file__).resolve().parents[1] / "windows-runtime-manifest.py")
manifest = importlib.util.module_from_spec(spec)
spec.loader.exec_module(manifest)

class RuntimeManifestTest(unittest.TestCase):
    def fixture(self, root, schema, omit=None):
        names = manifest.RUNTIME_V1 if schema == 1 else ((manifest.RUNTIME_V1 | {"service-trust.exe"}) if schema == 2 else (manifest.RUNTIME_V1 | {"service-trust.exe", "orbireach_ffi.dll"}))
        entries = []
        root.mkdir()
        for name in sorted(names - ({omit} if omit else set())):
            path = root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(name.encode())
            entries.append({"path":name,"size":path.stat().st_size,"sha256":manifest.digest(path)})
        (root/"build-manifest.json").write_text(json.dumps({"schema":schema,"versionLabel":root.name,"files":entries}), encoding="utf-8")

    def test_historical_and_current_manifests(self):
        with tempfile.TemporaryDirectory() as directory:
            base=Path(directory)
            for schema in (1,2,3):
                root=base/f"dist-v6.12.30.0{schema}-dev-fixture"
                self.fixture(root,schema)
                dest=base/f"copy-{schema}"
                manifest.copy_verified(root,dest)
                self.assertEqual((dest/"service-trust.exe").exists(),schema>=2)
                package=base/(root.name+".zip")
                manifest.package(root,package)
                with zipfile.ZipFile(package) as z:
                    self.assertEqual(len(z.namelist()),13+schema)
                    self.assertEqual(root.name+"/service-trust.exe" in z.namelist(),schema>=2)
                    self.assertEqual(root.name+"/orbireach_ffi.dll" in z.namelist(),schema==3)

    def test_current_missing_helper_and_unknown_schema_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            base=Path(directory)
            for schema,omit in ((2,"service-trust.exe"),(3,"orbireach_ffi.dll"),(4,None)):
                root=base/f"dist-v6.12.30.0{schema}-dev-fixture"
                self.fixture(root,schema,omit)
                with self.assertRaises(ValueError):
                    manifest.copy_verified(root,base/f"copy-{schema}")
                with self.assertRaises(ValueError):
                    manifest.package(root,base/(root.name+".zip"))

if __name__=="__main__":
    unittest.main()
