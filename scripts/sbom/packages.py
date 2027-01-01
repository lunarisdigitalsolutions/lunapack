"""Build wrapper graphs using staged packages, without resolving unpublished versions online."""

import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile

from bom import check, component, inventory, read, save, sha, write


PLATFORMS = {'win-x64': 'win64', 'linux-x64': 'linux-x64', 'linux-arm64': 'linux-arm64',
             'osx-x64': 'macos-x64', 'osx-arm64': 'macos-arm64'}
TOOL = 'Lunaris.Lunapack.Luna'
STAGE = Path('release-staging')
OUTPUT = Path('sbom/production')
FILENAME = 'bom.cdx.json'


def verify_native(bom, rid, version, binary):
    check(bom)
    root = bom['metadata']['component']
    if (root['name'], root['version'], root['hashes']) != ('luna-' + rid, version, sha(binary)):
        raise ValueError(f'Native payload mismatch: {rid}')


def npm(version):
    packages = STAGE / 'packages/npm'
    entry = packages / 'lunapack'
    wrapper = read(entry / 'package.json')
    optional = wrapper['optionalDependencies']
    if len(optional) != len(PLATFORMS) or wrapper['version'] != version:
        raise ValueError('Invalid npm wrapper')
    children = []
    for rid, suffix in PLATFORMS.items():
        directory = packages / ('lunapack-' + suffix)
        manifest = read(directory / 'package.json')
        name = manifest['name']
        if name != wrapper['name'] + '-' + suffix or optional[name] != version or manifest['version'] != version:
            raise ValueError(f'Unresolved optional dependency: {name}')
        bom = read(STAGE / 'packages/native' / rid / FILENAME)
        verify_native(bom, rid, version, (directory / ('luna.exe' if rid == 'win-x64' else 'luna')).read_bytes())
        manifest['files'].append(FILENAME)
        write(directory / 'package.json', manifest)
        save(directory / FILENAME, bom)
        package = component(name, version, 'pkg:npm/' + name.replace('@', '%40') + '@' + version, manifest['license'])
        package['scope'] = 'optional'
        children.append(package)
    wrapper['files'].append(FILENAME)
    write(entry / 'package.json', wrapper)
    root = component(wrapper['name'], version, 'pkg:npm/' + wrapper['name'].replace('@', '%40') + '@' + version, wrapper['license'])
    result = inventory(root, children)
    save(entry / FILENAME, result)
    write(OUTPUT / 'npm-wrapper.cdx.json', result)


def nuspec(package, name, version, kind):
    metadata = ET.fromstring(package.read(name + '.nuspec')).find('{*}metadata')
    if (metadata.findtext('{*}id'), metadata.findtext('{*}version'),
            metadata.find('.//{*}packageType').get('name')) != (name, version, kind):
        raise ValueError(f'Unexpected nuspec: {name}')
    if metadata.findall('.//{*}dependency'):
        raise ValueError(f'Unexpected additional dependencies: {name}')
    return component(name, version, f'pkg:nuget/{name}@{version}', metadata.findtext('{*}license'))


def native_packages(version):
    children = []
    for rid in PLATFORMS:
        name = TOOL + '.' + rid
        with ZipFile(STAGE / 'nuget' / f'{name}.{version}.nupkg') as package:
            child = nuspec(package, name, version, 'DotnetToolRidPackage')
            child['scope'] = 'optional'
            children.append(child)
            prefix = f'tools/any/{rid}/'
            bom = json.loads(package.read(prefix + FILENAME))
            verify_native(bom, rid, version, package.read(prefix + ('luna.exe' if rid == 'win-x64' else 'luna')))
            staged = STAGE / 'packages/native' / rid / FILENAME
            if staged.exists() and read(staged) != bom:
                raise ValueError(f'Archive and NuGet inventories differ: {rid}')
            save(OUTPUT / f'cli-{rid}.cdx.json', bom)
    return children


def nuget(version):
    children = native_packages(version)
    root = component(TOOL, version, f'pkg:nuget/{TOOL}@{version}', 'MIT')
    save(OUTPUT / 'nuget-wrapper.cdx.json', inventory(root, children))


def verify_wrapper(version):
    with ZipFile(STAGE / 'nuget' / f'{TOOL}.{version}.nupkg') as package:
        root = nuspec(package, TOOL, version, 'DotnetTool')
        settings = ET.fromstring(package.read('tools/any/any/DotnetToolSettings.xml'))
        mapping = sorted((x.get('RuntimeIdentifier'), x.get('Id')) for x in settings.iter('RuntimeIdentifierPackage'))
        if mapping != sorted((rid, TOOL + '.' + rid) for rid in PLATFORMS):
            raise ValueError('Unexpected NuGet runtime mapping')
        bom = json.loads(package.read(FILENAME))
        if bom != read(OUTPUT / 'nuget-wrapper.cdx.json') or root != bom['metadata']['component']:
            raise ValueError('NuGet wrapper inventory mismatch')


if __name__ == '__main__':
    {'npm': npm, 'native': native_packages, 'nuget': nuget, 'verify': verify_wrapper}[sys.argv[1]](sys.argv[2])
