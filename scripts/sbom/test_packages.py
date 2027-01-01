import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from bom import component, inventory, read, sha, write
import packages as p


class PackageTests(unittest.TestCase):
    @patch.dict(os.environ, GITHUB_SHA='test')
    def test_staged_packages(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(p, 'STAGE', Path(temp)), \
                patch.object(p, 'OUTPUT', Path(temp) / 'production'):
            npm = p.STAGE / 'packages/npm'
            nuget = p.STAGE / 'nuget'
            nuget.mkdir()
            entry = {'name': '@example/lunapack', 'version': '1.2.3', 'files': [], 'license': 'MIT'}
            optional = {}
            mapping = ''
            for rid, suffix in p.PLATFORMS.items():
                binary = 'luna.exe' if rid == 'win-x64' else 'luna'
                root = component('luna-' + rid, '1.2.3')
                root['hashes'] = sha(rid.encode())
                bom = inventory(root, [component('runtime', '1')])
                write(p.STAGE / 'packages/native' / rid / p.FILENAME, bom)
                directory = npm / ('lunapack-' + suffix)
                name = entry['name'] + '-' + suffix
                optional[name] = '1.2.3'
                write(directory / 'package.json', dict(entry, name=name))
                (directory / binary).write_bytes(rid.encode())
                tool = p.TOOL + '.' + rid
                mapping += f'<RuntimeIdentifierPackage RuntimeIdentifier="{rid}" Id="{tool}"/>'
                with ZipFile(nuget / f'{tool}.1.2.3.nupkg', 'w') as z:
                    z.writestr(tool + '.nuspec', spec(tool, 'DotnetToolRidPackage'))
                    z.writestr(f'tools/any/{rid}/{binary}', rid.encode())
                    z.writestr(f'tools/any/{rid}/{p.FILENAME}', json.dumps(bom))
            write(npm / 'lunapack/package.json', dict(entry, optionalDependencies=optional))
            p.npm('1.2.3')
            p.native_packages('1.2.3')
            self.assertEqual(len(list(p.OUTPUT.glob('cli-*.cdx.json'))), 5)
            self.assertFalse((p.OUTPUT / 'nuget-wrapper.cdx.json').exists())
            p.nuget('1.2.3')
            for ecosystem in ['npm', 'nuget']:
                wrapper = read(p.OUTPUT / f'{ecosystem}-wrapper.cdx.json')
                self.assertEqual(len(wrapper['dependencies'][0]['dependsOn']), 5)
            with ZipFile(nuget / f'{p.TOOL}.1.2.3.nupkg', 'w') as z:
                z.writestr(p.TOOL + '.nuspec', spec(p.TOOL, 'DotnetTool'))
                z.writestr(p.FILENAME, json.dumps(wrapper))
                z.writestr('tools/any/any/DotnetToolSettings.xml', f'<settings>{mapping}</settings>')
            p.verify_wrapper('1.2.3')
            (npm / 'lunapack-win64/luna.exe').write_bytes(b'changed')
            with self.assertRaisesRegex(ValueError, 'payload mismatch'):
                p.npm('1.2.3')


def spec(name, kind):
    return (f'<package><metadata><id>{name}</id><version>1.2.3</version><license>MIT</license>'
            f'<packageTypes><packageType name="{kind}"/></packageTypes></metadata></package>')
