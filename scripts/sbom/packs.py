"""Catalog tracked pack payloads. Never run or resolve consumer install scripts."""

import json
import os
from pathlib import Path
import re
import subprocess

import yaml

from bom import component, edge, inventory, prop, save, sha, write


def catalog():
    files = subprocess.check_output(['git', 'ls-files', '-z', 'projects/packs']).decode().split('\0')
    manifests = {}
    for path in sorted(Path('projects/packs').glob('*/*/pack.yml')):
        m = yaml.safe_load(path.read_bytes())
        if not m.get('draft') and path.as_posix() in files:
            manifests[m['id'] + '@' + str(m['version'])] = (path.parent, m)
    components, edges, unresolved = [], [], []
    for key, (directory, m) in manifests.items():
        item = component(m['id'], str(m['version']), 'pkg:generic/lunapack/' + key, m.get('license'))
        components.append(item)
        props = item['properties'] = []
        children = []
        for dep in m.get('packs', []):
            target = dep['id'] + '@' + str(dep.get('version', ''))
            if target in manifests:
                children.append('pkg:generic/lunapack/' + target)
                if 'condition' in dep:
                    props.append(prop('conditional-pack', json.dumps(dep)))
            else:
                unresolved.append([key, 'pack', target])
                props.append(prop('unresolved-pack', target))
        for hooks in m.get('hooks', {}).values():
            for hook in hooks:
                props.append(prop('downstream-hook', json.dumps(hook)))
                unresolved.append([key, 'consumer hook', hook])
        for path in files:
            if not path.startswith(directory.as_posix() + '/'):
                continue
            data = Path(path).read_bytes()
            file = component(path, str(m['version']), kind='file')
            file['hashes'] = sha(data)
            components.append(file)
            children.append(file['bom-ref'])
            if re.search(r'/(vendor|third.party)/|\.(dll|woff2?|zip|nupkg|min.js)$', path, re.I):
                file['properties'] = [prop('vendor', 'identity requires review')]
                unresolved.append([key, 'vendor', path])
            if path.endswith('/pack.yml'):
                continue
            # Templates can contain conditional syntax and version parameters.
            # Retain declarations verbatim instead of guessing an installed version.
            if re.search(r'/(package.json|dotnet-tools.json)(/|$)|\.(csproj|props|targets)$', path):
                file.setdefault('properties', []).append(prop('downstream-template', data.decode('utf8')))
                unresolved.append([key, 'consumer template', path])
        edges.append(edge(item['bom-ref'], children))
    write('sbom/reports/unresolved-packs.json', unresolved)
    print(f'{len(manifests)} pack versions; {len(unresolved)} unresolved or downstream declarations')
    return inventory(component('LunaPack catalog', os.environ['GITHUB_SHA'], license_id='MIT'), components, edges)


if __name__ == '__main__':
    save('sbom/production/packs.cdx.json', catalog())
