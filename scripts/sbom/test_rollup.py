import os
import unittest
from unittest.mock import patch

from rollup import tooling


@patch.dict(os.environ, GITHUB_SHA='test')
class ToolTests(unittest.TestCase):
    def test_registry_fixture_release_is_in_the_tool_graph(self):
        graph = tooling()
        zot, = [item for item in graph['components'] if item['name'] == 'project-zot/zot']
        self.assertEqual(zot['purl'], 'pkg:github/project-zot/zot@' + zot['version'])
        self.assertIn(zot['bom-ref'], graph['dependencies'][0]['dependsOn'])
        with patch('rollup.Path.read_text', return_value="$zotVersion = 'v9.8.7'"):
            self.assertIn('pkg:github/project-zot/zot@9.8.7', tooling()['dependencies'][0]['dependsOn'])

    def test_missing_registry_pin_cannot_silently_drop_zot(self):
        with patch('rollup.Path.read_text', return_value=''):
            with self.assertRaisesRegex(ValueError, 'pinned Zot'):
                tooling()
