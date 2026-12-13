"""Check structured package roots and component ownership without installing."""
from pathlib import Path
import unittest
import uuid

from package_support import WORKSPACE, application_directory, payload_component, sample_bible_relative


REQUIRED = ('ScriptureCompare.exe', 'ScriptureCompare.dll', 'ScriptureCompare.runtimeconfig.json',
            'ScriptureCompare.deps.json', 'hostfxr.dll')
METADATA = {'sample_bible': 'cmn-cu89s_usfm.zip'}


class PayloadLayoutTests(unittest.TestCase):
    def setUp(self):
        # Keep fixtures for diagnosis; never remove anything in a user install.
        self.root = WORKSPACE / 'obj/payload-layout-tests' / uuid.uuid4().hex
        self.root.mkdir(parents=True, exist_ok=False)

    def publish(self, root):
        root.mkdir(parents=True, exist_ok=True)
        for name in REQUIRED:
            (root / name).write_bytes(b'layout-only fixture, not an executable')

    def test_complete_app_is_the_runtime_root(self):
        self.publish(self.root / 'app')
        self.assertEqual(application_directory(self.root), self.root / 'app')

    def test_flat_input_cannot_build_a_new_package(self):
        self.publish(self.root)
        with self.assertRaises(FileNotFoundError):
            application_directory(self.root)

    def test_old_flat_archives_remain_verifiable(self):
        self.publish(self.root)
        self.assertEqual(application_directory(self.root, allow_legacy_flat=True), self.root)

    def test_mixed_runtime_roots_are_rejected(self):
        self.publish(self.root / 'app')
        (self.root / 'ScriptureCompare.dll').write_bytes(b'old flat duplicate')
        with self.assertRaises(ValueError):
            application_directory(self.root)

    def test_incomplete_runtime_is_rejected(self):
        (self.root / 'app').mkdir()
        (self.root / 'app/ScriptureCompare.exe').write_bytes(b'not a runtime')
        with self.assertRaises(FileNotFoundError):
            application_directory(self.root)

    def test_bundled_bible_has_a_resource_path_and_retained_component(self):
        relative = sample_bible_relative(METADATA)
        self.assertEqual(relative, 'resources/bibles/cmn-cu89s_usfm.zip')
        self.assertEqual(payload_component(relative, METADATA), 'BIBLE')

    def test_source_names_cannot_escape_the_bible_resource_directory(self):
        for name in ('../bible.zip', 'other/bible.zip', r'other\bible.zip', 'C:bible.zip'):
            with self.subTest(name=name), self.assertRaises(ValueError):
                sample_bible_relative({'sample_bible': name})

    def test_runtime_tools_guides_and_managed_materials_keep_their_components(self):
        for name, expected in (('app/ScriptureCompare.exe', 'CORE'), ('app/hostfxr.dll', 'CORE'),
                               ('app/third-party/managed/manifest.json', 'CORE'),
                               ('app/tools/sword/runtime/SwordExport.exe', 'SWORD'),
                               ('app/tools/sword/dependency-notices/source.zip', 'SWORD'),
                               ('docs/First-Use.txt', 'GUIDES')):
            with self.subTest(name=name):
                self.assertEqual(payload_component(name, METADATA), expected)

    def test_loose_root_files_and_unrecognized_bibles_are_not_packaged(self):
        for name in ('ScriptureCompare.exe', 'hostfxr.dll', 'cmn-cu89s_usfm.zip',
                     'resources/bibles/a-user-download.zip', 'bible-library/catalog.json'):
            with self.subTest(name=name), self.assertRaises(ValueError):
                payload_component(name, METADATA)


if __name__ == '__main__':
    unittest.main()
