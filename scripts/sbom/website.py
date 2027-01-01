import os
from pathlib import Path
import sys

from bom import component, prop, read, save, subset


def classify(graph, evidence, build):
    paths = {p['value'].replace('\\', '/'): c for c in graph['components']
             for p in c.get('properties', []) if p['name'] == 'cdx:npm:package:path'}
    if evidence.keys() - paths.keys():
        raise ValueError(f'Unresolved emitted packages: {evidence.keys() - paths.keys()}')
    for name, files in evidence.items():
        if not files or not all((build / f).is_file() for f in files):
            raise ValueError(f'Missing chunk/asset for {name}')
        paths[name]['properties'].extend(prop('emitted', f) for f in files)
    for name in ('react', 'react-dom', '@fontsource-variable/jetbrains-mono', '@fontsource-variable/space-grotesk'):
        files = evidence['node_modules/' + name]
        if name.startswith('@fontsource') and not any('.woff' in f for f in files):
            raise ValueError(f'Missing emitted font for {name}')
    shipped = {paths[key]['bom-ref'] for key in evidence}
    for scope in ('production', 'development'):
        root = component('website-' + scope, os.environ['GITHUB_SHA'], license_id='MIT', kind='application')
        yield subset(graph, root, lambda c: (c['bom-ref'] in shipped) == (scope == 'production'))


if __name__ == '__main__':
    graph, evidence = sys.argv[1:]
    build = Path('projects/website/src/build')
    prod, dev = classify(read(graph), read(evidence), build)
    save('sbom/production/website.cdx.json', prod)
    save('sbom/development/website-build.cdx.json', dev)
    (build / 'bom.cdx.json').write_bytes(Path('sbom/production/website.cdx.json').read_bytes())
