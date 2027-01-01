"""Reconcile locked NuGet runtime assets with the NativeAOT compiler inputs."""

from pathlib import Path
import sys

from bom import component, prop, read, save, sha, subset


def native(graph, assets, response, binary, rid, version):
    target = assets['targets']['net11.0/' + rid]
    paths = response.replace('\\', '/').lower()
    selected = set()
    missing = []
    for key, package in target.items():
        runtime = [file for kind in ('runtime', 'native') for file in package.get(kind, {})
                   if not file.endswith('_._')]
        if not runtime:
            continue
        if '/' + key.lower() + '/' in paths or package.get('native'):
            selected.add(key.lower())
        else:
            missing.append(key)
    runtime_name = 'Microsoft.NETCore.App.Runtime.NativeAOT.' + rid
    downloads = assets['project']['frameworks']['net11.0']['downloadDependencies']
    runtime_version = next(x['version'][1:].split(',')[0] for x in downloads if x['name'] == runtime_name)
    if not selected or f'/{runtime_name.lower()}/{runtime_version}/' not in paths:
        raise ValueError('No matching NativeAOT runtime/compiler evidence')
    root = component('luna-' + rid, version, license_id='MIT', kind='application')
    root['hashes'] = sha(binary)
    root['properties'] = [prop('evidence', 'RID runtime/native assets and ILC inputs; trimming and system libraries unknown'),
                          *[prop('restore-only', k) for k in missing]]
    key = lambda c: (c['name'] + '/' + c['version']).lower()
    result = subset(graph, root, lambda c: key(c) in selected)
    unmatched = selected.difference(map(key, result['components']))
    if unmatched:
        raise ValueError(f'Missing NuGet components: {unmatched}')
    runtime = component(runtime_name, runtime_version, f'pkg:nuget/{runtime_name}@{runtime_version}', 'MIT')
    result['components'].append(runtime)
    result['dependencies'][0]['dependsOn'].append(runtime['bom-ref'])
    return result


if __name__ == '__main__':
    rid, version, graph = sys.argv[1:]
    project = Path('projects/cli/src/Lunapack.Cli')
    configuration = Path('Release/net11.0') / rid
    publish = project / 'bin' / configuration / 'publish'
    obj = project / 'obj'
    response = (obj / configuration / 'native/luna.ilc.rsp').read_text(encoding='utf-8-sig')
    binary = publish / ('luna.exe' if rid.startswith('win-') else 'luna')
    save(publish / 'bom.cdx.json', native(read(graph), read(obj / 'project.assets.json'),
                                          response, binary.read_bytes(), rid, version))
