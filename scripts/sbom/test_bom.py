import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from bom import check, component, edge, inventory, merge, subset, write


@patch.dict(os.environ, GITHUB_SHA='revision')
class GraphTests(unittest.TestCase):
    def sample(self):
        return inventory(component('root', '1'), [component('a', '1'), component('b', '1')],
                         [edge('a@1', ['b@1'])])

    def test_split(self):
        result = subset(self.sample(), component('dev', '1'), lambda c: c['name'] == 'b')
        check(result)
        self.assertEqual(result['dependencies'], [edge('dev@1', ['b@1'])])

    def test_revision(self):
        bom = self.sample()
        with patch.dict(os.environ, GITHUB_SHA='another'):
            with self.assertRaisesRegex(ValueError, 'Cross-revision'):
                check(bom)

    def test_merge_occurrences(self):
        with tempfile.TemporaryDirectory() as tmp:
            files = [Path(tmp) / name for name in ['first.json', 'second.json']]
            for f in files:
                write(f, self.sample())
            result = merge(component('all', '1'), files, Path(tmp) / 'all.json')
            self.assertEqual(len(result['components']), 6)
            for f in files:
                self.assertIn(edge(f.stem + ':a@1', [f.stem + ':b@1']), result['dependencies'])
