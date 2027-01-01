"""Assemble each scope exclusively from this workflow's checkout and artifacts."""

import os
from pathlib import Path
import re
import sys

from bom import component, inventory, merge, prop, read, save, subset
from packages import PLATFORMS


def tooling():
    tools = [('nuget', name, data['version']) for name, data in read('dotnet-tools.json')['tools'].items()]
    fixture = Path('scripts/Start-LocalOciRegistry.ps1').read_text(encoding='utf-8-sig')
    pins = re.findall(r"^\$zotVersion\s*=\s*'v(\d+\.\d+\.\d+)'\s*$", fixture, re.MULTILINE)
    if len(pins) != 1:
        raise ValueError('Expected one pinned Zot release in the local OCI registry fixture')
    tools.append(('github', 'project-zot/zot', pins[0]))
    # Direct tool versions from the setup actions and the pack integration tests.
    tools.extend([
        ('nuget', 'CycloneDX', '6.3.2'), ('npm', '%40cyclonedx/cyclonedx-npm', '7.0.1'),
        ('github', 'CycloneDX/cyclonedx-cli', '0.27.2'), ('github', 'aquasecurity/trivy', '0.77.0'),
        ('github', 'oras-project/oras', '1.5.0'), ('pypi', 'pyyaml', '6.0.3'),
        ('github', 'rhysd/actionlint', '1.7.12'), ('github', 'zizmorcore/zizmor', '1.33.1'),
        ('github', 'gitleaks/gitleaks', '8.30.1'), ('npm', 'npm', '11.21.3'),
        ('npm', '%40commitlint/cli', '21.3.0'), ('npm', '%40commitlint/config-conventional', '21.3.0'),
        ('generic', 'dotnet-sdk', read('global.json')['sdk']['version'])])
    root = component('repository-tools', os.environ['GITHUB_SHA'])
    root['properties'] = [prop('coverage', 'Direct tool pins only; excludes Actions and runner baseline')]
    return inventory(root, [component(name.replace('%40', '@'), version, f'pkg:{kind}/{name}@{version}')
                            for kind, name, version in tools])


def rollup(release, source):
    revision = os.environ['GITHUB_SHA']
    prod = Path('sbom/production')
    dev = Path('sbom/development')
    expected = {'website', 'packs'}
    if release not in ('inventory', 'preview', 'stable', 'website'):
        raise ValueError(f'Unknown inventory scope: {release}')
    if release != 'website':
        expected.update('cli-' + rid for rid in PLATFORMS)
    if release in ('preview', 'stable'):
        expected.add('nuget-wrapper')
    if release == 'stable':
        expected.update(['image', 'npm-wrapper'])
    if {p.name for p in prod.iterdir()} != {name + '.cdx.json' for name in expected}:
        raise ValueError(f'Wrong production input set for {release}: {list(prod.iterdir())}')
    label = 'Website and packs' if release == 'website' else 'LunaPack'
    production = merge(component(label + ' production', revision, kind='application'),
                       sorted(prod.glob('*.cdx.json')), 'sbom/production.cdx.json')
    if release == 'website':
        save(dev / 'tools.cdx.json', tooling())
        merge(component(label + ' development', revision, kind='application'),
              [dev / 'tools.cdx.json', dev / 'website-build.cdx.json'], 'sbom/development.cdx.json')
        return
    shipped = {c['purl'].lower() for c in production['components'] if c.get('purl', '').startswith('pkg:nuget/')}
    solution = subset(read(source / 'solution.json'), component('solution-build-tests', revision),
                      lambda c: c['purl'].lower() not in shipped)
    for item in solution['components']:
        # Analyzer packages excluded from runtime are required for development.
        item['scope'] = 'required'
    save(dev / 'solution.cdx.json', solution)
    save(dev / 'tools.cdx.json', tooling())
    save(dev / 'root.cdx.json', subset(read(source / 'root.json'), component('root-npm', revision), lambda c: True))
    merge(component('LunaPack development', revision, kind='application'),
          [dev / f'{name}.cdx.json' for name in ('solution', 'tools', 'root', 'website-build')],
          'sbom/development.cdx.json')


if __name__ == '__main__':
    rollup(sys.argv[1], Path(sys.argv[2]))
