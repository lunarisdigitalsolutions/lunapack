"""Report findings separately from incomplete scan execution and coverage."""

from collections import defaultdict
import os
from pathlib import Path
import subprocess
import sys

from bom import read, write
from license_policy import ALLOWED, MISSING, assess, cell, license_table, load_policy


def license_evidence(items):
    declarations = defaultdict(set)
    missing = []
    for item in items:
        identity = item.get('purl', item['bom-ref'])
        choices = set()
        for choice in item.get('licenses', []):
            license = choice.get('license', {})
            value = choice.get('expression') or license.get('id') or license.get('name')
            if value and value.strip().upper() not in MISSING:
                choices.add(value)
        if not choices:
            missing.append(item['bom-ref'])
        declarations[identity].update(choices)
    return {'missing': missing, 'conflictingOrMultiple': {k: sorted(v) for k, v in declarations.items() if len(v) > 1},
             'declared': {k: sorted(v) for k, v in declarations.items()}}


def license_findings(items, evidence, policy):
    rows = {}
    for item in items:
        properties = {prop['name'] for prop in item.get('properties', [])}
        if 'lunapack:inventory' in properties:
            continue  # The metadata subject is not a dependency.
        if item['type'] == 'file' and not item.get('licenses') and 'lunapack:vendor' not in properties:
            continue  # First-party pack files inherit the pack license.
        name = item.get('purl', item['bom-ref'])
        status, detail = assess(evidence['declared'][name], policy)
        if status != ALLOWED:
            rows[name] = (name, status, detail)
    return sorted(rows.values(), key=lambda row: (-row[1], row[0].lower()))


def security_summary(results):
    lines = []
    for severity in ('CRITICAL', 'HIGH'):
        findings = defaultdict(set)
        for result in results:
            for finding in result.get('Vulnerabilities', []):
                if finding.get('Severity') != severity:
                    continue
                fields = tuple(finding.get(key) or '—' for key in (
                    'VulnerabilityID', 'PkgName', 'InstalledVersion', 'FixedVersion'))
                findings[fields].add(result.get('Target') or '—')
        lines.extend([f'#### {severity.title()} ({len(findings)})', ''])
        if not findings:
            lines.extend(['No matching findings in the scanned packages.', ''])
            continue
        lines.extend(['| Advisory | Package | Installed | Fix version | Target |',
                      '| --- | --- | --- | --- | --- |'])
        for fields, targets in sorted(findings.items()):
            values = (*fields, ', '.join(sorted(targets)))
            lines.append('| ' + ' | '.join(map(cell, values)) + ' |')
        lines.append('')
    return lines


def audit(scope, directory):
    path = directory / f'{scope}.cdx.json'
    reports = directory / 'reports'
    items = read(path)['components']
    evidence = license_evidence(items)
    write(reports / f'{scope}-licenses.json', evidence)
    review = license_findings(items, evidence, load_policy())
    messages = [f"{scope}: {len(items)} components; {len(evidence['missing'])} missing licenses; "
                f"{len(evidence['conflictingOrMultiple'])} conflicting or multiple declarations"]
    expected = {i['purl'] for i in items if 'purl' in i}
    failures = []
    vulnerabilities = None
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
            if scanner == 'vuln':
                vulnerabilities = results
            if not scanned.intersection(expected):
                raise ValueError('No matching package coverage')
        except (ValueError, OSError, subprocess.CalledProcessError) as error:
            failures.append(f'{scope}/{scanner}: {error}')
    write(reports / f'{scope}-status.json', {'summary': messages, 'errors': failures})
    for line in messages + failures:
        print(line)
    if os.getenv('GITHUB_STEP_SUMMARY'):
        with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf8') as summary:
            print(f'## {scope.title()} dependency audit\n', file=summary)
            for line in messages + failures:
                print('- ' + cell(line), file=summary)
            print('\n### Security findings\n', file=summary)
            if vulnerabilities is None:
                print('Vulnerability scan incomplete. Check the status and coverage reports.\n', file=summary)
            else:
                print('\n'.join(security_summary(vulnerabilities)), file=summary)
            print('\n### Licenses requiring attention\n', file=summary)
            print('\n'.join(license_table(review)) if review else 'No license policy exceptions found.', file=summary)
            print('\nFull scanner output and coverage: `inventory-reports`.\n', file=summary)
    return failures


if __name__ == '__main__':
    errors = [failure for scope in sys.argv[1:] for failure in audit(scope, Path('sbom'))]
    sys.exit(bool(errors))
