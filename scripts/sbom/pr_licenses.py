"""Review new lockfile versions without installing or executing PR code."""

from concurrent.futures import ThreadPoolExecutor
import json
import os
import re
import subprocess
import sys
from urllib.parse import quote, urlsplit
from urllib.request import urlopen
import xml.etree.ElementTree as ET

from license_policy import ALLOWED, REVIEW, assess, license_table, load_policy


NPM_LOCKS = {'package-lock.json', 'projects/website/package-lock.json'}
PACKAGE_NAME = re.compile(r'(?:@[a-z0-9._-]+/)?[a-z0-9][a-z0-9._-]*', re.I)
VERSION = re.compile(r'\d[\w.+-]{0,127}', re.ASCII)


def git(*args):
    return subprocess.check_output(['git', *args])


def packages(revision):
    if not re.fullmatch(r'[0-9a-f]{40}', revision):
        raise ValueError('Expected a full commit SHA')
    packages = {}
    entries = git('ls-tree', '-rz', revision, '--', *sorted(NPM_LOCKS),
                  'dotnet-tools.json', 'projects/cli/src').decode().split('\0')
    for entry in filter(None, entries):
        metadata, path = entry.split('\t', 1)
        mode, kind, oid = metadata.split()
        if path not in NPM_LOCKS and path != 'dotnet-tools.json' and not path.endswith('/packages.lock.json'):
            continue
        if mode not in ('100644', '100755') or kind != 'blob' or int(git('cat-file', '-s', oid)) > 16_000_000:
            raise ValueError('Expected a regular dependency lockfile under 16 MB')
        data = json.loads(git('cat-file', 'blob', oid))
        if path in NPM_LOCKS:
            for location, package in data['packages'].items():
                if not location.startswith('node_modules/') or package.get('link'):
                    continue
                name = package.get('name') or location.rsplit('node_modules/', 1)[-1]
                version = package.get('version') or '(unknown version)'
                resolved = package.get('resolved')
                source = urlsplit(resolved) if resolved else None
                key = ('npm', name, version)
                packages[key] = packages.get(key, True) and (
                    source is None or (source.scheme == 'https' and source.netloc == 'registry.npmjs.org'))
        elif path == 'dotnet-tools.json':
            for name, tool in data['tools'].items():
                packages['nuget', name.lower(), tool['version'].lower()] = True
        else:
            for target in data['dependencies'].values():
                for name, package in target.items():
                    if package.get('resolved') and package.get('type') != 'Project':
                        packages['nuget', name.lower(), package['resolved'].lower()] = True
    return packages


def registry_license(kind, name, version):
    encoded_version = quote(version, safe='')
    encoded_name = quote(name, safe='')
    if kind == 'npm':
        url = f'https://registry.npmjs.org/{encoded_name}/{encoded_version}'
    else:
        url = f'https://api.nuget.org/v3-flatcontainer/{encoded_name}/{encoded_version}/{encoded_name}.nuspec'
    with urlopen(url, timeout=5) as response:
        data = response.read(2_000_001)
    if len(data) > 2_000_000:
        raise ValueError('Registry metadata exceeds response limit')
    if kind == 'npm':
        metadata = json.loads(data)
        if metadata.get('name') != name or metadata.get('version') != version:
            raise ValueError('Registry identity did not match')
        return metadata.get('license')
    # ElementTree does not dereference external entities; reject declarations
    # altogether so registry metadata stays a small, data-only document.
    if b'<!DOCTYPE' in data.upper() or b'<!ENTITY' in data.upper():
        raise ValueError('Invalid registry metadata')
    metadata = ET.fromstring(data).find('{*}metadata')
    if metadata is None or (metadata.findtext('{*}id') or '').lower() != name:
        raise ValueError('Registry identity did not match')
    license = metadata.find('{*}license')
    return license.text if license is not None and license.get('type') == 'expression' else None


def findings(base, head):
    policy = load_policy()
    before, after = packages(base), packages(head)
    changes = sorted(key for key in after if key not in before or after[key] != before[key])

    def review(key):
        kind, name, version = key
        label = f'{kind}: {name}@{version}'
        if not after[key] or not PACKAGE_NAME.fullmatch(name) or not VERSION.fullmatch(version):
            return label, REVIEW, 'Package source or version requires manual verification'
        try:
            status, detail = assess([registry_license(kind, name, version)], policy)
        except (ValueError, ET.ParseError, OSError):
            status, detail = REVIEW, 'Registry license metadata could not be verified'
        return label, status, detail

    with ThreadPoolExecutor(max_workers=12) as executor:
        rows = [row for row in executor.map(review, changes[:300]) if row[1] != ALLOWED]
    rows.extend((f'{kind}: {name}@{version}', REVIEW, 'Registry lookup limit reached; verify manually')
                for kind, name, version in changes[300:])
    return sorted(rows, key=lambda row: (-row[1], row[0].lower()))


if __name__ == '__main__':
    if len(sys.argv) not in (4, 5) or sys.argv[1] != 'review':
        raise SystemExit('Usage: pr_licenses.py review BASE_SHA HEAD_SHA')
    # Accept the old comment output argument during the workflow transition.
    base, head = sys.argv[2:4]
    rows = findings(base, head)
    summary = ['## New and upgraded dependency licenses', '']
    summary.extend(license_table(rows) if rows else ['No new dependency license exceptions found.'])
    with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf8') as file:
        print('\n'.join(summary), file=file)
