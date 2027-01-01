"""Report findings separately from incomplete scan execution and coverage."""

from collections import defaultdict
import os
from pathlib import Path
import subprocess
import sys

from bom import read, write


def license_evidence(items):
    declarations = defaultdict(set)
    missing = []
    for item in items:
        identity = item.get('purl', item['bom-ref'])
        choices = set()
        for choice in item.get('licenses', []):
            license = choice.get('license', {})
            value = choice.get('expression') or license.get('id') or license.get('name')
            # CycloneDX for .NET emits this name for URL-only NuGet licenses.
            if value and value.strip().upper() not in ('', 'UNKNOWN', 'UNKNOWN - SEE URL', 'NOASSERTION', 'NONE'):
                choices.add(value)
        if not choices:
            missing.append(item['bom-ref'])
        declarations[identity].update(choices)
    return {'missing': missing, 'conflictingOrMultiple': {k: sorted(v) for k, v in declarations.items() if len(v) > 1},
            'declared': {k: sorted(v) for k, v in declarations.items()}}


def audit(scope, directory):
    path = directory / f'{scope}.cdx.json'
    reports = directory / 'reports'
    items = read(path)['components']
    evidence = license_evidence(items)
    write(reports / f'{scope}-licenses.json', evidence)
    messages = [f"{scope}: {len(items)} components; {len(evidence['missing'])} missing licenses; "
                f"{len(evidence['conflictingOrMultiple'])} conflicting or multiple declarations"]
    expected = {i['purl'] for i in items if 'purl' in i}
    failures = []
    for scanner in ('license', 'vuln'):
        report = reports / f'{scope}-{scanner}.json'
        try:
            subprocess.run(['trivy', 'sbom', '--scanners', scanner, '--format', 'json', '--list-all-pkgs',
                            '--exit-code', '0', '--output', report, path], check=True)
            results = read(report).get('Results', [])
            scanned = {p.get('Identifier', {}).get('PURL') for r in results for p in r.get('Packages', [])} - {None}
            missing = sorted(expected - scanned)
            findings = sum(len(r.get('Licenses' if scanner == 'license' else 'Vulnerabilities', [])) for r in results)
            messages.append(f'{scope}/{scanner}: {findings} findings; {len(missing)}/{len(expected)} purls absent from package list')
            write(reports / f'{scope}-{scanner}-coverage.json', {
                'missingPurls': missing, 'noPurl': [i['bom-ref'] for i in items if not i.get('purl')]})
            if missing:
                print('::warning::' + messages[-1])
            if not scanned.intersection(expected):
                raise ValueError('No matching package coverage')
        except (ValueError, OSError, subprocess.CalledProcessError) as error:
            failures.append(f'{scope}/{scanner}: {error}')
    write(reports / f'{scope}-status.json', {'summary': messages, 'errors': failures})
    for line in messages + failures:
        print(line)
    if os.getenv('GITHUB_STEP_SUMMARY'):
        with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf8') as summary:
            for line in messages + failures:
                print('- ' + line, file=summary)
    return failures


if __name__ == '__main__':
    errors = [failure for scope in sys.argv[1:] for failure in audit(scope, Path('sbom'))]
    sys.exit(bool(errors))
