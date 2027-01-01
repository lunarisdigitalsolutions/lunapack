"""Small CycloneDX 1.6 graph operations shared by the distribution jobs."""

import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile


def read(path):
    return json.loads(Path(path).read_bytes())


def write(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + '\n', encoding='utf8', newline='\n')


def sha(data):
    return [{'alg': 'SHA-256', 'content': hashlib.sha256(data).hexdigest()}]


def prop(name, value):
    return {'name': 'lunapack:' + name, 'value': str(value)}


def component(name, version, purl=None, license_id=None, kind='library'):
    item = {'type': kind, 'name': name, 'version': version,
            'bom-ref': purl or f'{name}@{version}'}
    if purl:
        item['purl'] = purl
    if license_id:
        item['licenses'] = [{'expression': license_id}]
    return item


def edge(ref, children):
    return {'ref': ref, 'dependsOn': sorted(set(children))}


def inventory(root, components, edges=()):
    # Attach orphaned subgraphs (e.g. build tools after removing runtime deps).
    incoming = {ref for e in edges for ref in e['dependsOn']}
    heads = [c['bom-ref'] for c in components if c['bom-ref'] not in incoming]
    return {'bomFormat': 'CycloneDX', 'specVersion': '1.6', 'version': 1,
            'metadata': {'component': root, 'properties': [prop('revision', os.environ['GITHUB_SHA'])]},
            'components': components, 'dependencies': [edge(root['bom-ref'], heads), *edges]}


def subset(bom, root, keep):
    items = [c for c in bom['components'] if keep(c)]
    refs = {c['bom-ref'] for c in items}
    edges = [edge(e['ref'], refs.intersection(e.get('dependsOn', [])))
             for e in bom.get('dependencies', []) if e['ref'] in refs]
    result = inventory(root, items, edges)
    for e in bom.get('dependencies', []):
        if e['ref'] == bom['metadata']['component'].get('bom-ref'):
            direct = refs.intersection(e.get('dependsOn', []))
            result['dependencies'][0] = edge(root['bom-ref'], direct.union(result['dependencies'][0]['dependsOn']))
    return result


def check(bom):
    if bom['specVersion'] != '1.6' or not bom['components']:
        raise ValueError('Expected non-empty CycloneDX 1.6 inventory')
    if prop('revision', os.environ['GITHUB_SHA']) not in bom['metadata']['properties']:
        raise ValueError('Cross-revision inventory')
    refs = [c['bom-ref'] for c in [bom['metadata']['component'], *bom['components']]]
    known = set(refs)
    if len(known) != len(refs):
        raise ValueError('Duplicate component reference')
    for e in bom['dependencies']:
        if not known.issuperset([e['ref'], *e.get('dependsOn', [])]):
            raise ValueError(f'Broken dependency: {e}')


def save(path, bom):
    check(bom)
    write(path, bom)
    subprocess.run(['cyclonedx', 'validate', '--input-file', path, '--fail-on-errors'], check=True)


def merge(root, paths, output):
    # Give every occurrence a separate ref: the same purl can resolve to
    # different children in different installations. Keep a flat scanner view.
    components, edges, inputs = [], [], []
    with tempfile.TemporaryDirectory() as tmp:
        for path in paths:
            bom = read(path)
            check(bom)
            prefix = Path(path).stem + ':'
            items = [bom['metadata']['component'], *bom['components']]
            items[0].setdefault('properties', []).append(prop('inventory', Path(path).name))
            for item in items:
                item['bom-ref'] = prefix + item['bom-ref']
            for e in bom['dependencies']:
                e['ref'] = prefix + e['ref']
                e['dependsOn'] = [prefix + r for r in e.get('dependsOn', [])]
            components.extend(items)
            edges.extend(bom['dependencies'])
            inputs.append(Path(tmp) / Path(path).name)
            write(inputs[-1], bom)
        merged = Path(tmp) / 'merged.json'
        subprocess.run(['cyclonedx', 'merge', '--input-files', *inputs, '--output-file', merged,
                        '--output-version', 'v1_6'], check=True)
        # CLI flat merge can collapse equivalent components and omit input roots.
        # Restore occurrence metadata and the exact edges from the checked inputs.
        merged_items = {c['bom-ref']: c for c in read(merged)['components']}
        for c in components:
            merged_items.setdefault(c['bom-ref'], c)
        expected = {c['bom-ref']: c.get('purl') for c in components}
        if len(expected) != len(components) or expected != {k: c.get('purl') for k, c in merged_items.items()}:
            raise ValueError('Unexpected component identity after merge')
        result = inventory(root, list(merged_items.values()), edges)
        save(output, result)
        return result
