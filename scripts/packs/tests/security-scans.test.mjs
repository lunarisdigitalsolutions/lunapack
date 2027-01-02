import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { readFileSync, symlinkSync } from 'node:fs'
import { delimiter, join } from 'node:path'
import { test } from 'node:test'

import { createWorkspace, skipWithoutLuna } from './support/workspace.mjs'

function useStubs(workspace) {
  const { write, cwd } = workspace
  for (const command of ['trivy', 'bicep']) {
    if (process.platform === 'win32') {
      write(
        `tools/${command}.cmd`,
        `@pwsh -NoProfile -File "%~dp0scripts\\${command}.ps1" %*\r\n`
      )
    } else {
      write(
        `tools/${command}`,
        `#!/bin/sh\nexec pwsh -NoProfile -File "$(dirname "$0")/scripts/${command}.ps1" "$@"\n`
      )
      workspace.run('chmod', ['+x', `tools/${command}`])
    }
  }
  return {
    PATH: [join(cwd, 'tools'), process.env.PATH].join(delimiter),
    SCANNER_LOG: join(cwd, 'scanner.log')
  }
}

function runScript(workspace, path, args, env, expected = 0) {
  const result = spawnSync('pwsh', ['-NoProfile', '-File', path, ...args], {
    cwd: workspace.cwd,
    env: { ...process.env, ...env },
    encoding: 'utf8',
    timeout: 30_000
  })
  if (result.error) throw result.error
  const output = `${result.stdout}${result.stderr}`
  assert.equal(result.status, expected, output)
  return output
}

test(
  'security packs install alongside the security foundation and Bicep lint',
  { skip: skipWithoutLuna },
  (t) => {
    const workspace = createWorkspace(t, {
      '.gitignore': '/local/\n',
      'eng/security/iac-suppressions.json': '[]\n'
    })
    const { install, read, write, exists, run, uninstall } = workspace
    install('foundation-security')
    install('azure-bicep-lint')
    for (const pack of [
      'security-sast',
      'security-container-scan',
      'security-iac-scan',
      'security-sbom-artifact'
    ]) {
      run(process.env.LUNA_CLI, ['validate', `${pack}@1.0.0`])
      install(pack)
    }

    const sast = read('.github/workflows/security-sast.yml')
    assert.match(sast, /pull_request:/)
    assert.match(sast, /security-events: write/)
    for (const step of ['init', 'analyze']) {
      assert.match(
        sast,
        new RegExp(`github/codeql-action/${step}@[a-f0-9]{40}`)
      )
    }
    assert.match(
      sast,
      /if: matrix.language == 'configure-codeql-language'[\s\S]+exit 1/
    )
    assert.match(sast, /languages: \$\{\{ matrix\.language \}\}/)
    assert.match(sast, /build-mode: \$\{\{ matrix\.build-mode \}\}/)
    assert.match(sast, /category: \/language:\$\{\{ matrix\.language \}\}/)
    const sampleMatrix = ['csharp', 'java-kotlin', 'javascript-typescript'].map(
      (language) =>
        [
          `          - language: ${language}`,
          `            build-mode: ${language === 'javascript-typescript' ? 'none' : 'autobuild'}`,
          '            runner: ubuntu-latest'
        ].join('\n')
    )
    const configuredSast = sast.replace(
      /^ {10}- language: configure-codeql-language\n {12}build-mode: none\n {12}runner: ubuntu-latest$/m,
      sampleMatrix.join('\n')
    )
    assert.notEqual(configuredSast, sast)
    write('.github/workflows/security-sast-configured.yml', configuredSast)
    const iac = read('.github/workflows/security-iac-scan.yml')
    assert.match(iac, /pull_request:/)
    assert.match(iac, /sha256sum --check/)
    assert.match(iac, /eng\/security\/iac-scan\.ps1/)
    for (const workflow of [
      'security-sast',
      'security-sast-configured',
      'security-iac-scan'
    ]) {
      if (process.env.ACTIONLINT) {
        run(process.env.ACTIONLINT, [
          '-shellcheck=',
          `.github/workflows/${workflow}.yml`
        ])
      }
    }
    assert.match(
      read('.github/actions/security-container-scan/action.yml'),
      /container-scan\.ps1/
    )
    assert.match(
      read('.github/actions/security-sbom-artifact/action.yml'),
      /upload-artifact@[a-f0-9]{40}/
    )
    assert.equal(read('eng/security/iac-suppressions.json'), '[]\n')
    assert.ok(exists('eng/tasks/lint.d/70-bicep.ps1'))
    assert.ok(exists('eng/security/dependency-scan.ps1'))
    assert.ok(exists('eng/infrastructure/bicepconfig.json'))
    assert.match(read('.gitignore'), /\/artifacts\/sbom\//)
    uninstall('security-sbom-artifact')
    assert.match(read('.gitignore'), /\/local\//)
    assert.doesNotMatch(read('.gitignore'), /\/artifacts\/sbom\//)
  }
)

test(
  'documented build keeps the staged SBOM and scans the image before publishing',
  { skip: skipWithoutLuna },
  (t) => {
    const workspace = createWorkspace(t)
    const { install, exists, write, run } = workspace
    install('security-container-scan')
    install('security-sbom-artifact')

    const page = readFileSync(
      new URL(
        '../../../docs/developer/packs/reference/packs/security-container-scan.md',
        import.meta.url
      ),
      'utf8'
    )
    const workflow = page.match(/```yaml\n([\s\S]+?)\n```/)?.[1]
    assert.ok(workflow, 'Expected a complete YAML build wiring example')
    assert.match(
      workflow,
      /run: \.\/eng\/build\.sh "\$BUILD_OUTPUT"[\s\S]+name: my-app\s+path: \$\{\{ env\.BUILD_OUTPUT \}\}[\s\S]+uses: \.\/\.github\/actions\/security-sbom-artifact\s+with:\s+build-directory: \$\{\{ env\.BUILD_OUTPUT \}\}\s+name: my-app/
    )
    assert.match(
      workflow,
      /docker buildx build --load --tag "\$IMAGE" \.[\s\S]+uses: \.\/\.github\/actions\/security-container-scan\s+with:\s+image: \$\{\{ env\.IMAGE \}\}[\s\S]+if: github.event_name == 'push' && github.ref == 'refs\/heads\/main'\s+run: docker push "\$IMAGE"/
    )
    for (const [, action] of workflow.matchAll(
      /uses: (\.\/\.github\/actions\/[a-z-]+)/g
    )) {
      assert.ok(exists(`${action}/action.yml`), action)
    }
    assert.doesNotMatch(workflow, /continue-on-error|always\(\)|--push/)
    if (process.env.ACTIONLINT) {
      const path = '.github/workflows/build-wiring-example.yml'
      write(path, workflow)
      run(process.env.ACTIONLINT, ['-shellcheck=', path])
    }
  }
)

test(
  'image and SBOM steps scan the built inputs and fail on scanner errors',
  { skip: skipWithoutLuna },
  (t) => {
    const workspace = createWorkspace(t)
    const { install, write, read, exists } = workspace
    install('security-container-scan')
    install('security-sbom-artifact')
    const env = useStubs(workspace)
    write(
      'tools/scripts/trivy.ps1',
      `
    $args -join ' ' | Add-Content -LiteralPath $env:SCANNER_LOG
    if ($env:TEST_TRIVY_EXIT) { exit [int]$env:TEST_TRIVY_EXIT }
    if ($args[0] -eq 'fs') {
      $output = $args[([array]::IndexOf($args, '--output') + 1)]
      $json = '{"bomFormat":"CycloneDX","specVersion":"1.6","components":[{"name":"fixture"}]}'
      Set-Content -LiteralPath $output -Value $json
    }
  `
    )
    const scanImage = 'eng/security/container-scan.ps1'
    const sbom = 'eng/tasks/build.d/90-sbom.ps1'
    runScript(workspace, scanImage, ['-Image', 'fixture:build'], env)
    assert.match(
      read('scanner.log'),
      /image .*--image-src docker.*--scanners vuln.*--pkg-types os[, ]library.*--severity HIGH[, ]CRITICAL.* fixture:build/
    )
    runScript(
      workspace,
      scanImage,
      ['-Image', 'fixture:build'],
      { ...env, TEST_TRIVY_EXIT: '10' },
      1
    )
    runScript(
      workspace,
      scanImage,
      ['-Image', 'fixture:build'],
      { ...env, TEST_TRIVY_EXIT: '1' },
      2
    )

    write('build output/app.txt', 'local build output')
    const args = ['-BuildDirectory', 'build output', '-Name', 'fixture']
    runScript(workspace, sbom, args, env)
    assert.match(
      read('scanner.log'),
      /fs .*--format cyclonedx.*[/\\]build output/
    )
    assert.equal(
      JSON.parse(read('artifacts/sbom/fixture.cdx.json')).components[0].name,
      'fixture'
    )
    runScript(workspace, sbom, args, { ...env, TEST_TRIVY_EXIT: '1' }, 2)
    assert.ok(!exists('artifacts/sbom/fixture.cdx.json'))
    runScript(
      workspace,
      sbom,
      ['-BuildDirectory', 'missing', '-Name', 'fixture'],
      env,
      2
    )
  }
)

test(
  'IaC scanner builds each Bicep file and enforces scoped, time-limited exceptions',
  { skip: skipWithoutLuna },
  (t) => {
    const workspace = createWorkspace(t)
    const { install, write, read } = workspace
    install('security-iac-scan')
    const env = useStubs(workspace)
    const scan = (expected = 0, overrides = {}) =>
      runScript(
        workspace,
        'eng/security/iac-scan.ps1',
        [],
        { ...env, ...overrides },
        expected
      )
    assert.match(scan(), /No infrastructure definitions/)
    write('eng/infrastructure/main.bicep', "output example string = 'hello'\n")
    write(
      'eng/infrastructure/modules storage/one.bicep',
      "output example string = 'world'\n"
    )
    write('eng/infrastructure/tf/main.tf', '# local fixture\n')
    write('eng/infrastructure/tf/extra.tf.json', '{}\n')
    write(
      'eng/infrastructure/template.json',
      '{"$schema":"https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#","resources":[]}'
    )
    write(
      'tools/scripts/bicep.ps1',
      `
    $args -join ' ' | Add-Content -LiteralPath $env:SCANNER_LOG
    if ($env:TEST_BICEP_FAIL -or $args[0] -ne 'build' -or
        $args[1] -notlike '*.bicep' -or -not (Test-Path -LiteralPath $args[1])) { exit 1 }
    Set-Content -LiteralPath $args[([array]::IndexOf($args, '--outfile') + 1)] -Value '{}'
  `
    )
    write(
      'tools/scripts/trivy.ps1',
      `
    $args -join ' ' | Add-Content -LiteralPath $env:SCANNER_LOG
    $type = $args[([array]::IndexOf($args, '--misconfig-scanners') + 1)]
    $output = $args[([array]::IndexOf($args, '--output') + 1)]
    $marker = @{ ID = 'LUNA-COVERAGE-001'; Severity = 'LOW'; Status = 'PASS' }
    $report = @{ SchemaVersion = 2; Trivy = @{ Version = '0.77.0' }; ArtifactType = 'filesystem' }
    if ($type -eq 'terraform') {
      if (-not (Test-Path -LiteralPath (Join-Path $args[-1] 'tf/main.tf'))) { exit 1 }
      Write-Output '2027-01-01T10:00:00Z INFO [terraform scanner] Scanning root module file_path="tf"'
      Write-Output '2027-01-01T10:00:00Z DEBUG [terraform parser] Added file module="root" file_path="tf/main.tf"'
      if ($env:TEST_REPORT -ne 'partial-module') {
        Write-Output '2027-01-01T10:00:00Z DEBUG [terraform parser] Added file module="root" file_path="tf/extra.tf.json"'
      }
      if ($env:TEST_REPORT -eq 'scanner-error') {
        Write-Output '2027-01-01T10:00:00Z ERROR [terraform parser] Error parsing file cause="raw fixture details"'
      }
      $report.Results = @(@{ Target = 'tf'; Class = 'config'; Type = $type; Misconfigurations = @($marker) })
    }
    else {
      if (-not (Test-Path -LiteralPath (Join-Path $args[-1] 'compiled/modules storage/one.bicep.json'))) { exit 1 }
      $report.Results = @(
        foreach ($target in 'compiled/main.bicep.json', 'compiled/modules storage/one.bicep.json', 'templates/template.json') {
          @{ Target = $target; Class = 'config'; Type = $type; Misconfigurations = @($marker) }
        }
      )
      if ($env:TEST_REPORT -ne 'clean') {
        $report.Results[1].Misconfigurations += @{ ID = 'AZU-0001'; Severity = 'HIGH'; Status = 'FAIL'; Message = 'raw fixture details' }
      }
      switch ($env:TEST_REPORT) {
        'schema-only' { $report = @{ SchemaVersion = 2 } }
        'empty' { $report.Results = @() }
        'partial' { $report.Results = @($report.Results[0], $report.Results[1]) }
        'unknown-target' { $report.Results[2].Target = '../template.json' }
        'wrong-scanner' { $report.Results[2].Type = 'terraform' }
        'malformed-result' { $report.Results[2].Misconfigurations = $marker }
        'malformed-finding' { $report.Results[1].Misconfigurations[1].Status = 'UNEXPECTED' }
        'missing-marker' { $report.Results[1].Misconfigurations = @($report.Results[1].Misconfigurations[1]) }
      }
    }
    foreach ($result in $report.Results) {
      $result.MisconfSummary = @{
        Successes = @($result.Misconfigurations | Where-Object Status -CEQ 'PASS').Count
        Failures = @($result.Misconfigurations | Where-Object Status -CEQ 'FAIL').Count
      }
    }
    if ($env:TEST_REPORT -eq 'partial-findings' -and $type -eq 'azure-arm') {
      $report.Results[1].Misconfigurations = @($marker)
    }
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $output
  `
    )
    const result = scan(1)
    assert.match(result, /AZU-0001.*modules storage\/one\.bicep/)
    assert.doesNotMatch(result, /raw fixture details/)
    assert.match(
      read('scanner.log'),
      /build .*main\.bicep[\s\S]*build .*modules storage.*one\.bicep/
    )
    assert.match(
      read('scanner.log'),
      /config .*--ignorefile=.*--misconfig-scanners terraform/
    )
    assert.match(read('scanner.log'), /--misconfig-scanners azure-arm/)
    assert.match(scan(0, { TEST_REPORT: 'clean' }), /Scanned 5/)
    for (const invalid of [
      'schema-only',
      'empty',
      'partial',
      'partial-module',
      'partial-findings',
      'unknown-target',
      'wrong-scanner',
      'malformed-result',
      'malformed-finding',
      'missing-marker',
      'scanner-error'
    ]) {
      const output = scan(2, { TEST_REPORT: invalid })
      assert.match(output, /IaC scan failed/)
      assert.doesNotMatch(output, /raw fixture details/)
    }

    const exception = {
      id: 'AZU-0001',
      path: 'modules storage/one.bicep',
      owner: 'platform-team',
      expires: '2999-01-01',
      reason: 'Reviewed fixture exception'
    }
    const suppress = (...entries) =>
      write('eng/security/iac-suppressions.json', JSON.stringify(entries))
    suppress(exception)
    assert.match(scan(), /Suppressed.*AZU-0001/)
    suppress({ ...exception, path: 'main.bicep' })
    scan(1)
    for (const invalid of [
      { owner: '' },
      { expires: '2000-01-01' },
      { expires: '2999-02-31' },
      { path: '**' }
    ]) {
      suppress({ ...exception, ...invalid })
      assert.match(scan(2), /suppression/i)
    }
    suppress()
    scan(2, { TEST_BICEP_FAIL: '1' })
    write('eng/infrastructure/tf/main.tf', '# trivy:ignore:AZU-0001\n')
    assert.match(scan(2), /inline suppressions/i)
  }
)

test(
  'IaC discovery rejects linked definitions and directories before scanning',
  { skip: skipWithoutLuna },
  (t) => {
    const workspace = createWorkspace(t)
    const { install, write, cwd } = workspace
    install('security-iac-scan')
    write('outside/example.tf', '# local fixture\n')
    write('eng/infrastructure/.keep', '')
    const scan = () =>
      runScript(workspace, 'eng/security/iac-scan.ps1', [], {}, 2)

    if (process.platform !== 'win32') {
      symlinkSync(
        join(cwd, 'outside', 'example.tf'),
        join(cwd, 'eng/infrastructure/linked.tf')
      )
      assert.match(scan(), /must not contain links: "linked.tf"/)
    }
    symlinkSync(
      join(cwd, 'outside'),
      join(cwd, 'eng/infrastructure/linked-directory'),
      process.platform === 'win32' ? 'junction' : 'dir'
    )
    assert.match(scan(), /must not contain links/)
  }
)
