import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

from audit import audit
from bom import component, write
from license_policy import ALLOWED, DENIED, REVIEW, assess, load_policy
from pr_licenses import findings


class LicensePolicyTests(unittest.TestCase):
    def test_spdx_choices_and_unknown_evidence(self):
        policy = load_policy()
        cases = [(['MIT'], ALLOWED), (['Apache-2.0 OR GPL-3.0-only'], ALLOWED),
                 (['(MIT OR GPL-3.0-only) AND Apache-2.0'], ALLOWED),
                 (['MIT AND LGPL-2.1-or-later'], DENIED),
                 (['GPL-2.0+ WITH Classpath-exception-2.0'], DENIED),
                 (['AGPL-3.0-only OR MPL-2.0'], REVIEW), (['MIT OR'], REVIEW),
                 (['LicenseRef-Custom'], REVIEW), (['Unknown - See URL'], REVIEW),
                 (['MIT', 'GPL-3.0-only'], REVIEW)]
        for declarations, status in cases:
            with self.subTest(declarations=declarations):
                self.assertEqual(assess(declarations, policy)[0], status)

    def test_audit_summary_keeps_all_high_and_critical_and_only_license_exceptions(self):
        items = [component('allowed-package', '1', 'pkg:npm/allowed-package@1', 'MIT'),
                 component('denied-package', '1', 'pkg:npm/denied-package@1', 'GPL-3.0-only'),
                 component('unknown-package', '1', 'pkg:npm/unknown-package@1'),
                 component('first-party-file', '1', kind='file')]
        vulnerabilities = [dict(Severity=severity, VulnerabilityID=advisory, PkgName='package',
                                InstalledVersion='1', FixedVersion='2')
                           for severity, advisory in [('CRITICAL', 'CVE-critical'), ('HIGH', 'CVE-high'),
                                                      ('MEDIUM', 'CVE-medium')]]

        def scan(args, **kwargs):
            result = {'Packages': [{'Identifier': {'PURL': c['purl']}} for c in items if 'purl' in c]}
            if args[args.index('--scanners') + 1] == 'vuln':
                result['Vulnerabilities'] = vulnerabilities
            write(args[args.index('--output') + 1], {'Results': [result]})

        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)
            summary = path / 'summary.md'
            write(path / 'production.cdx.json', {'components': items})
            with patch('audit.subprocess.run', side_effect=scan), patch.dict(os.environ, GITHUB_STEP_SUMMARY=str(summary)):
                self.assertEqual(audit('production', path), [])
            text = summary.read_text(encoding='utf8')
            for value in ['CVE-high', 'CVE-critical', 'denied-package', 'unknown-package']:
                self.assertIn(value, text)
            for value in ['CVE-medium', 'allowed-package', 'first-party-file']:
                self.assertNotIn(value, text)
            self.assertIn('CVE-medium', (path / 'reports/production-vuln.json').read_text(encoding='utf8'))

    def test_pr_checks_new_versions_for_license_exceptions(self):
        before = {('npm', 'upgraded', '1'): True, ('npm', 'unchanged', '1'): True}
        after = {('npm', 'upgraded', '2'): True, ('npm', 'unchanged', '1'): True,
                 ('nuget', 'new', '2'): True, ('npm', 'git', '1'): False}
        with patch('pr_licenses.packages', side_effect=[before, after]), \
                patch('pr_licenses.registry_license', side_effect=lambda kind, name, version: (
                    'LGPL-2.1-only' if name == 'upgraded' else 'MIT')) as registry:
            rows = findings('base', 'head')
        self.assertEqual([(row[0], row[1]) for row in rows], [('npm: upgraded@2', DENIED), ('npm: git@1', REVIEW)])
        self.assertEqual(registry.call_count, 2)

    def test_pr_review_writes_only_the_job_summary(self):
        script = Path(__file__).with_name('pr_licenses.py').resolve()
        revision = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)
            summary = path / 'summary.md'
            legacy_output = path / 'comment.md'
            subprocess.run([sys.executable, '-B', str(script), 'review', revision, revision, str(legacy_output)],
                           check=True, env={**os.environ, 'GITHUB_STEP_SUMMARY': str(summary)})
            report = summary.read_text(encoding='utf8')
            self.assertIn('## New and upgraded dependency licenses', report)
            self.assertIn('No new dependency license exceptions found.', report)
            self.assertFalse(legacy_output.exists())
