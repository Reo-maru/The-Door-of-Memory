import contextlib
import io
import json
from pathlib import Path
import random
import tempfile
import unittest
from pack_large_sources import pack_sources
from restore_large_sources import restore_sources


class LargeSourceTransferTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.base = Path(self.temp.name)
        self.source, self.target = self.base/'source', self.base/'target'
        self.source.mkdir(); self.target.mkdir()
        self.files = ['Assets/Osaka_Land/fbxOsaka.fbx', 'Assets/Osaka_Land/fbxOsaka.fbx.meta']
        rng = random.Random(23)
        self.data = [bytes(rng.randrange(256) for _ in range(250_000)), b'guid: retained-original-guid\n']
        for name, data in zip(self.files, self.data):
            p = self.source/name; p.parent.mkdir(parents=True, exist_ok=True); p.write_bytes(data)
        self.quiet = contextlib.redirect_stdout(io.StringIO())
        self.quiet.__enter__(); self.addCleanup(self.quiet.__exit__, None, None, None)
        self.parts = self.base/'parts'
        self.manifest_path = pack_sources(self.source, self.parts, self.files, chunk_bytes=40_000)
        self.manifest = json.loads(self.manifest_path.read_text())

    def test_byte_exact_round_trip_across_part_boundaries(self):
        self.assertGreater(len(self.manifest['parts']), 2)
        self.assertTrue(all(p['bytes'] <= 40_000 for p in self.manifest['parts']))
        restore_sources(self.manifest_path, self.parts, self.target)
        for name, data in zip(self.files, self.data):
            self.assertEqual((self.target/name).read_bytes(), data)
        self.assertFalse(any(self.target.glob('.memorydoor-restore-*')))

    def test_existing_matching_meta_is_unchanged(self):
        meta = self.target/self.files[1]; meta.parent.mkdir(parents=True); meta.write_bytes(self.data[1])
        before = meta.stat().st_mtime_ns
        restore_sources(self.manifest_path, self.parts, self.target)
        self.assertEqual(meta.stat().st_mtime_ns, before)

    def test_existing_different_file_is_preserved(self):
        p = self.target/self.files[0]; p.parent.mkdir(parents=True); p.write_bytes(b'local edits')
        with self.assertRaises(FileExistsError): restore_sources(self.manifest_path, self.parts, self.target)
        self.assertEqual(p.read_bytes(), b'local edits')
        self.assertFalse((self.target/self.files[1]).exists())

    def test_corrupt_part_restores_nothing(self):
        p = self.parts/self.manifest['parts'][1]['name']; data = bytearray(p.read_bytes()); data[7] ^= 1; p.write_bytes(data)
        with self.assertRaises(ValueError): restore_sources(self.manifest_path, self.parts, self.target)
        self.assertEqual(list(self.target.iterdir()), [])

    def test_missing_part_restores_nothing(self):
        (self.parts/self.manifest['parts'][0]['name']).rename(self.parts/'missing.part')
        with self.assertRaises(ValueError): restore_sources(self.manifest_path, self.parts, self.target)
        self.assertEqual(list(self.target.iterdir()), [])

    def test_verify_only_writes_no_assets(self):
        restore_sources(self.manifest_path, self.parts, self.target, verify_only=True)
        self.assertEqual(list(self.target.iterdir()), [])

    def test_payload_checksum_failure_restores_nothing(self):
        self.manifest['files'][0]['sha256'] = '0'*64
        self.manifest_path.write_text(json.dumps(self.manifest))
        with self.assertRaises(ValueError): restore_sources(self.manifest_path, self.parts, self.target)
        self.assertEqual(list(self.target.iterdir()), [])

    def test_manifest_path_traversal_is_rejected(self):
        self.manifest['files'][0]['path'] = '../outside.fbx'
        self.manifest_path.write_text(json.dumps(self.manifest))
        with self.assertRaises(ValueError): restore_sources(self.manifest_path, self.parts, self.target)
        self.assertFalse((self.base/'outside.fbx').exists())

    def test_existing_export_is_preserved(self):
        before = self.manifest_path.read_bytes()
        with self.assertRaises(FileExistsError): pack_sources(self.source, self.parts, self.files)
        self.assertEqual(before, self.manifest_path.read_bytes())


if __name__ == '__main__':
    unittest.main()
