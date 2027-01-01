from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from audit import audit, license_evidence
from bom import component, read, write


class AuditTests(unittest.TestCase):
    def test_preserves_expression_and_flags_conflicts(self):
        purl = 'pkg:npm/tool@1'
        expression = 'MIT OR Apache-2.0'
        choices = license_evidence([component('tool', '1', purl, expression),
                                    component('tool', '1', purl, 'BSD-3-Clause'),
                                    component('unknown', '1')])
        self.assertEqual(choices['missing'], ['unknown@1'])
        self.assertEqual(choices['conflictingOrMultiple'][purl], ['BSD-3-Clause', expression])

    @patch.dict('os.environ', GITHUB_STEP_SUMMARY='')
    @patch('audit.subprocess.run', side_effect=FileNotFoundError('scanner missing'))
    def test_scanner_failure_is_visible(self, run):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)
            write(path / 'production.cdx.json', {'components': [component('unknown', '1')]})
            errors = audit('production', path)
            self.assertEqual(run.call_count, 2)
            self.assertEqual(len(errors), 2)
            self.assertEqual(read(path / 'reports/production-status.json')['errors'], errors)
