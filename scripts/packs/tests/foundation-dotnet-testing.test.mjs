// Installs the foundation-dotnet-testing composite and runs real test projects
// with it: one project for each role, the check of the roles, the coverage
// report, the databases in containers, and a mutation run.
//
// The tests download NuGet packages and container images. Set LUNA_CLI to the
// Luna executable. They need Git, PowerShell 7, the .NET 10 SDK, and a
// container engine that runs Linux images. Without LUNA_CLI, or locally
// without a container engine, the tests that need it are skipped.

import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import {
  appendFileSync,
  cpSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  readdirSync,
  rmSync,
  writeFileSync
} from 'node:fs'
import { tmpdir } from 'node:os'
import { basename, dirname, join, resolve } from 'node:path'
import { test } from 'node:test'

import { loadConfig } from '../generate-catalog.mjs'

const composite = 'foundation-dotnet-testing'
const luna = process.env.LUNA_CLI ? resolve(process.env.LUNA_CLI) : null
const skip = !luna && !process.env.CI ? 'LUNA_CLI is not set' : false
const engine = spawnSync('docker', ['info', '--format', '{{.OSType}}'], {
  encoding: 'utf8'
})
const skipContainers =
  skip ||
  (engine.stdout?.trim() !== 'linux' && !process.env.CI
    ? 'no container engine for Linux images'
    : false)

// The SDK that the .NET repository pack pins. A pipeline can have a newer one.
const { sdk } = JSON.parse(
  readFileSync(
    join(
      loadConfig().catalogFolder,
      'dotnet-sdk-10/1.0.0/fragments/global.json/dotnet-sdk-10.json'
    ),
    'utf8'
  )
)

function fixture(t, existing = {}) {
  const root = mkdtempSync(join(tmpdir(), 'luna-dotnet-testing-'))
  t.after(() => rmSync(root, { recursive: true, force: true, maxRetries: 5 }))
  const cwd = join(root, 'repository')
  mkdirSync(cwd)
  const environment = {
    ...process.env,
    CI: 'false',
    DOTNET_CLI_UI_LANGUAGE: 'en-US',
    DOTNET_NOLOGO: '1',
    LUNAPACK_USER_PROFILE: join(root, 'profile'),
    MSBUILDDISABLENODEREUSE: '1',
    NO_COLOR: '1',
    TEST_DATABASE_IMAGE: undefined,
    TEST_DOTNET_ROLES: undefined,
    TEST_DOTNET_TIMEOUT: undefined
  }
  const run = (command, args, { fails = false, env = {} } = {}) => {
    const result = spawnSync(command, args, {
      cwd,
      encoding: 'utf8',
      env: { ...environment, ...env },
      input: '',
      timeout: 600_000
    })
    if (result.error) throw result.error
    const output = `${result.stdout}${result.stderr}`
    assert.equal(
      result.status !== 0,
      fails,
      `${command} ${args.join(' ')}\n${output}`
    )
    return output
  }
  const write = (path, content) => {
    mkdirSync(dirname(join(cwd, path)), { recursive: true })
    writeFileSync(join(cwd, path), content)
  }
  write('global.json', JSON.stringify({ sdk }))
  for (const [path, content] of Object.entries(existing)) write(path, content)
  run('git', ['init', '--quiet'])
  cpSync(loadConfig().catalogFolder, join(cwd, '.catalog'), { recursive: true })
  appendFileSync(join(cwd, '.git/info/exclude'), '.catalog/\n')
  const runLuna = (...args) => run(luna, [...args, '--suppress-next-steps'])
  runLuna('init')
  runLuna('sources', 'add', 'local', 'catalog', '.catalog')
  const quiet = ['--scripts', 'skip', '--skip-instructions']
  const apply =
    (command) =>
    (id, ...parameters) =>
      runLuna(
        command,
        id,
        ...quiet,
        ...parameters.flatMap((parameter) => ['--parameter', parameter])
      )
  return {
    run,
    write,
    exists: (path) => existsSync(join(cwd, path)),
    read: (path) => readFileSync(join(cwd, path), 'utf8'),
    list: (path) => readdirSync(join(cwd, path)),
    remove: (path) => rmSync(join(cwd, path), { recursive: true }),
    install: apply('install'),
    update: apply('update'),
    uninstall: (id) => runLuna('uninstall', id, ...quiet),
    task: (options) =>
      run('pwsh', ['-NoProfile', '-File', './test.ps1'], options)
  }
}

const project = (references = []) =>
  references.length === 0
    ? '<Project Sdk="Microsoft.NET.Sdk" />\n'
    : `<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup>\n${references
        .map((path) => `    <ProjectReference Include="../../${path}" />\n`)
        .join('')}  </ItemGroup>\n</Project>\n`

function addShop({ write }, testFolder = 'tests/Shop.UnitTests') {
  write('src/Shop/Shop.csproj', project())
  write(
    'src/Shop/Price.cs',
    `namespace Shop;

public static class Price
{
    public static decimal WithDiscount(decimal price, bool isMember)
    {
        if (isMember && price > 100)
        {
            return price * 0.9m;
        }

        return price;
    }
}
`
  )
  write(
    `${testFolder}/Shop.UnitTests.csproj`,
    project(['src/Shop/Shop.csproj'])
  )
  write(
    `${testFolder}/PriceTests.cs`,
    `namespace Shop.UnitTests;

public class PriceTests
{
    [Test]
    [Arguments(200, 180)]
    [Arguments(50, 50)]
    public async Task Members_get_a_discount_above_the_limit(decimal price, decimal expected)
    {
        var total = Price.WithDiscount(price, isMember: true);

        await Assert.That(total).IsEqualTo(expected);
    }
}
`
  )
}

function addSchema({ write }) {
  write(
    'tests/Shop.IntegrationTests/ShopSchema.cs',
    `using IntegrationTesting;

namespace Shop.IntegrationTests;

public class ShopSchema : IDatabaseSchema
{
    public IReadOnlyCollection<string> TablesToKeep => ["countries"];

    public async Task CreateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = DatabaseServer.Connect(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE countries (code varchar(2) PRIMARY KEY);
            INSERT INTO countries VALUES ('DE');
            CREATE TABLE orders (id int PRIMARY KEY);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
`
  )
}

// The same tests run against both engines. Every test adds the same key, so
// that a database with the rows of another test fails them.
function addDatabaseTests(repository) {
  const { write } = repository
  addSchema(repository)
  write('tests/Shop.IntegrationTests/Shop.IntegrationTests.csproj', project())
  write(
    'tests/Shop.IntegrationTests/OrderTests.cs',
    `using IntegrationTesting;

namespace Shop.IntegrationTests;

public class OrderTests : DatabaseTest<ShopSchema>
{
    [Test]
    [Repeat(5)]
    [ParallelLimiter<TwoAtOnce>]
    public async Task Each_test_starts_with_a_clean_database(CancellationToken cancellationToken)
    {
        await using var connection = DatabaseServer.Connect(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO orders VALUES (1); SELECT (SELECT count(*) FROM orders) * 10 + (SELECT count(*) FROM countries)";

        var counts = await command.ExecuteScalarAsync(cancellationToken);

        await Assert.That(Convert.ToInt32(counts, null)).IsEqualTo(11);
        await Assert.That(connection.Database).IsEqualTo("test_1").Or.IsEqualTo("test_2");
    }
}
`
  )
  write(
    'tests/Shop.IntegrationTests/TwoAtOnce.cs',
    `using TUnit.Core.Interfaces;

namespace Shop.IntegrationTests;

public class TwoAtOnce : IParallelLimit
{
    public int Limit => 2;
}
`
  )
}

test('CI has the tools that the tests need', () => {
  if (!process.env.CI) return
  assert.ok(luna, 'Set LUNA_CLI to the Luna executable.')
  assert.equal(engine.stdout?.trim(), 'linux')
})

for (const version of ['1.0.0', '1.0.1']) {
  test(`testing packs resolve together at ${version}`, { skip }, (t) => {
    const { install, read, uninstall, exists } = fixture(t)
    const database = 'dotnet-integration-tests'
    install(`${database}@${version}`, 'testDatabase=postgresql')
    const server = 'eng/testing/integration/DatabaseServer.cs'
    const original = read(server)
    assert.match(original, /PostgreSqlBuilder/)
    install(`${composite}@${version}`, 'tier=advanced')
    const lock = read('lunapack-lock.yml')
    for (const pack of [
      composite,
      'dotnet-testing',
      'dotnet-coverage',
      'dotnet-architecture-tests',
      database,
      'dotnet-mutation-tests'
    ]) {
      assert.ok(lock.includes(`packPath: ${pack}/${version}`), pack)
    }
    assert.equal(read(server), original)
    uninstall(composite)
    assert.equal(read(server), original)
    assert.ok(!exists('eng/build/dotnet-coverage.props'))
  })
}

test(
  'an upgrade with explicit choices keeps PostgreSQL and the advanced tier',
  { skip },
  (t) => {
    const { install, update, read, exists } = fixture(t)
    const choices = ['tier=advanced', 'testDatabase=postgresql']
    install(`${composite}@1.0.0`, ...choices)
    update(`${composite}@1.0.1`, ...choices)
    assert.match(
      read('eng/testing/integration/DatabaseServer.cs'),
      /PostgreSqlBuilder/
    )
    assert.doesNotMatch(
      read('eng/packages/dotnet-integration-tests.props'),
      /SqlClient/
    )
    assert.ok(exists('eng/testing/mutation-tests.ps1'))
  }
)

test('the role of a project comes from its name', { skip }, (t) => {
  const { run, write, install } = fixture(t)
  install(composite, 'tier=core')
  const evaluate = (name, body = '') => {
    const path = `roles/${name}/${name}.csproj`
    write(path, `<Project Sdk="Microsoft.NET.Sdk">${body}</Project>\n`)
    return path
  }
  const all = [
    'TUnit',
    'Respawn',
    'TUnit.AspNetCore',
    'Testcontainers.MsSql',
    'TngTech.ArchUnitNET.TUnit'
  ]
  for (const [name, role, packages] of [
    ['Shop', 'none', []],
    ['Shop.Contest', 'none', []],
    ['UnitTests', 'unit', all.slice(0, 1)],
    ['Shop.UnitTests', 'unit', all.slice(0, 1)],
    ['Shop.IntegrationTests', 'integration', all.slice(0, 4)],
    ['Shop.ApiTests', 'api', all.slice(0, 4)],
    ['Shop.ArchitectureTests', 'architecture', [all[0], all[4]]]
  ]) {
    const { Properties, Items } = JSON.parse(
      run('dotnet', [
        'msbuild',
        evaluate(name),
        '-getProperty:TestRole,IsPackable',
        '-getItem:PackageReference'
      ])
    )
    assert.equal(Properties.TestRole, role, name)
    const found = Items.PackageReference.map(({ Identity }) => Identity)
    assert.deepEqual(
      all.filter((id) => found.includes(id)),
      packages,
      name
    )
    assert.equal(found.length, new Set(found).size, `${name}: ${found}`)
    run('dotnet', [
      'msbuild',
      `roles/${name}/${name}.csproj`,
      '-t:CheckTestRole'
    ])
  }

  const reference = (id) =>
    `<ItemGroup><PackageReference Include="${id}" /></ItemGroup>`
  const role = (value) =>
    `<PropertyGroup><TestRole>${value}</TestRole></PropertyGroup>`
  for (const [name, body, code] of [
    ['Shop.Tests', '', 'TESTROLE001'],
    ['Shop.UnitTest', '', 'TESTROLE001'],
    ['Shop.unittests', '', 'TESTROLE001'],
    ['ShopUnitTests', '', 'TESTROLE001'],
    ['Shop.EndToEndTests', '', 'TESTROLE001'],
    ['Shop.UnitTests.IntegrationTests', '', 'TESTROLE001'],
    ['Wrong.UnitTests', role('integration'), 'TESTROLE002'],
    ['Wrong.Role', role('unit'), 'TESTROLE002'],
    ['Shop.Checks', reference('TUnit'), 'TESTROLE003'],
    ['Shop.Verify', reference('xunit.v3'), 'TESTROLE003'],
    ['Other.UnitTests', reference('NUnit'), 'TESTROLE004']
  ]) {
    const output = run(
      'dotnet',
      ['msbuild', evaluate(name, body), '-t:CheckTestRole'],
      { fails: true }
    )
    assert.match(output, new RegExp(`error ${code}: `), name)
  }
  // A restore finds the mistake too, before a lock file is written.
  assert.match(
    run('dotnet', ['restore', 'roles/Shop.Tests'], { fails: true }),
    /TESTROLE001/
  )
  for (const name of ['Old.Tests', 'Old.UnitTests']) {
    const body = role('custom') + reference('NUnit')
    const path = evaluate(name, body)
    run('dotnet', ['msbuild', path, '-t:CheckTestRole'])
    const references = run('dotnet', [
      'msbuild',
      path,
      '-getItem:PackageReference'
    ])
    assert.match(references, /"NUnit"/)
    assert.doesNotMatch(references, /"TUnit"/)
  }
})

for (const [name, body, error] of [
  [
    'Shop.Checks',
    '<ItemGroup><PackageReference Include="TUnit" /></ItemGroup>',
    'TESTROLE003'
  ],
  [
    'Shop.UnitTests',
    '<PropertyGroup><TestRole>none</TestRole></PropertyGroup>',
    'TESTROLE002'
  ]
]) {
  test(
    `the test task validates ${name} before selecting roles`,
    { skip },
    (t) => {
      const { install, write, task } = fixture(t)
      install('dotnet-testing')
      write(
        `${name}.csproj`,
        `<Project Sdk="Microsoft.NET.Sdk">${body}</Project>`
      )
      assert.match(task({ fails: true }), new RegExp(error))
    }
  )
}

test(
  'NuGet package IDs are case insensitive in the role check',
  { skip },
  (t) => {
    const { install, write, run } = fixture(t)
    install('dotnet-testing')
    write(
      'Shop.UnitTests.csproj',
      '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="tunit" /></ItemGroup></Project>'
    )
    run('dotnet', ['msbuild', 'Shop.UnitTests.csproj', '-t:CheckTestRole'])
  }
)

test(
  'the test task drops stale reports even with no automated projects',
  { skip },
  (t) => {
    const { install, write, exists, task } = fixture(t)
    install('dotnet-testing')
    for (const custom of [false, true]) {
      if (custom) {
        write(
          'Other.Tests.csproj',
          '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TestRole>custom</TestRole></PropertyGroup></Project>'
        )
      }
      write(
        'artifacts/test-results/Old.UnitTests/old.cobertura.xml',
        '<coverage />'
      )
      assert.match(task(), /There is no \.NET test project/)
      assert.ok(!exists('artifacts/test-results'))
    }
  }
)

test(
  'discovery keeps Git-quoted and case-distinct Linux paths',
  {
    skip: skip || process.platform !== 'linux'
  },
  (t) => {
    const { install, write, task, run } = fixture(t)
    install('dotnet-testing')
    const paths = [
      'upper',
      'Upper',
      'tab\t[one]',
      'line\n[two]',
      'line\r\n[three]',
      'quoted"name'
    ].map((folder) => `${folder}/Shop.UnitTests.csproj`)
    for (const path of paths) {
      write(
        path,
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TestRole>custom</TestRole></PropertyGroup></Project>'
      )
    }
    run('git', ['add', '--', paths[0], paths[2], paths[4]])
    const output = task()
    for (const path of paths)
      assert.ok(output.includes(`custom: ${path}`), output)
  }
)

test(
  'the .NET runner executes tests in a Git-quoted Linux directory',
  { skip: skip || process.platform !== 'linux' },
  (t) => {
    const repo = fixture(t)
    repo.install('dotnet-testing')
    addShop(repo, 'tests/quoted"\t[one]\r\nfolder')
    assert.match(repo.task(), /succeeded: 2/)
  }
)

test(
  'a backslash in a Linux project path fails before PowerShell can follow it',
  { skip: skip || process.platform !== 'linux' },
  (t) => {
    const { install, read, write, task } = fixture(t)
    install('dotnet-testing')
    const path = 'tests/slash\\name/Shop.UnitTests.csproj'
    const sibling = 'tests/slash/name/Shop.UnitTests.csproj'
    write(path, project())
    const check = () => {
      const output = task({ fails: true })
      assert.ok(output.includes(`Rename ${path}`), output)
      assert.match(output, /literal backslash/)
      assert.doesNotMatch(output, /Not run, because TestRole is custom/)
    }
    check()
    write('.git/info/exclude', `${read('.git/info/exclude')}\n/${sibling}\n`)
    write(
      sibling,
      '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TestRole>custom</TestRole></PropertyGroup></Project>'
    )
    check()
  }
)

test(
  'a Git-quoted Linux project file name cannot redirect the SDK to another project',
  { skip: skip || process.platform !== 'linux' },
  (t) => {
    const repo = fixture(t)
    repo.install('dotnet-testing')
    repo.write('Shop".UnitTests.csproj', project())
    assert.match(repo.task({ fails: true }), /Rename Shop"\.UnitTests\.csproj/)
  }
)

test('a reference of the project replaces a default', { skip }, (t) => {
  const { run, write, install } = fixture(t)
  install('dotnet-repository')
  install(composite, 'tier=core')
  const common = ['TUnit']
  const database = [
    ...common,
    'Microsoft.Data.SqlClient',
    'Respawn',
    'Testcontainers.MsSql',
    'TUnit.AspNetCore'
  ]
  const own = (id) =>
    `<PackageReference Include="${id}" PrivateAssets="compile" />`
  for (const [name, packages] of [
    ['Own.UnitTests', common],
    ['Own.IntegrationTests', database],
    ['Own.ApiTests', database],
    ['Own.ArchitectureTests', [...common, 'TngTech.ArchUnitNET.TUnit']]
  ]) {
    const path = `roles/${name}/${name}.csproj`
    write(
      path,
      `<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>${packages.map(own).join('')}</ItemGroup></Project>\n`
    )
    const { Items } = JSON.parse(
      run('dotnet', ['msbuild', path, '-getItem:PackageReference'])
    )
    for (const id of packages) {
      assert.deepEqual(
        Items.PackageReference.filter(({ Identity }) => Identity === id).map(
          ({ PrivateAssets }) => PrivateAssets
        ),
        ['compile'],
        `${name}: ${id}`
      )
    }
    for (const graph of ['false', 'true']) {
      run('dotnet', [
        'restore',
        path,
        '--force-evaluate',
        '-warnaserror:NU1504',
        `-p:RestoreUseStaticGraphEvaluation=${graph}`
      ])
    }
  }

  // An update of a default stays.
  const path = 'roles/Updated.UnitTests/Updated.UnitTests.csproj'
  write(
    path,
    '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Update="TUnit" VersionOverride="1.95.5" /></ItemGroup></Project>\n'
  )
  const { Items } = JSON.parse(
    run('dotnet', ['msbuild', path, '-getItem:PackageReference'])
  )
  assert.deepEqual(
    Items.PackageReference.filter(({ Identity }) => Identity === 'TUnit').map(
      ({ VersionOverride }) => VersionOverride
    ),
    ['1.95.5']
  )
})

test('only C# test projects get the database helpers', { skip }, (t) => {
  const { run, write, install } = fixture(t)
  install('dotnet-integration-tests')
  for (const [extension, helpers] of [
    ['csproj', true],
    ['fsproj', false],
    ['vbproj', false]
  ]) {
    const path = `roles/${extension}/Shop.IntegrationTests.${extension}`
    write(path, project())
    const { Items } = JSON.parse(
      run('dotnet', ['msbuild', path, '-getItem:Compile,PackageReference'])
    )
    assert.equal(
      Items.Compile.some(({ Identity }) => Identity.includes('DatabasePool')),
      helpers,
      extension
    )
    assert.ok(
      Items.PackageReference.some(({ Identity }) => Identity === 'Respawn'),
      extension
    )
  }
})

for (const [engine, driver, container] of [
  ['sqlserver', 'Microsoft.Data.SqlClient', 'Testcontainers.MsSql'],
  ['postgresql', 'Npgsql', 'Testcontainers.PostgreSql']
]) {
  const installDatabase = (t) => {
    const repo = fixture(t)
    repo.install('dotnet-integration-tests', `testDatabase=${engine}`)
    return repo
  }

  test(
    `${engine}: root projects compile only their own helpers once`,
    { skip },
    (t) => {
      const { write, run, list } = installDatabase(t)
      const helpers = list('eng/testing/integration').sort()
      for (const [name, include] of [
        ['Shop', false],
        ['Shop.UnitTests', false],
        ['Shop.IntegrationTests', true],
        ['Shop.ApiTests', true]
      ]) {
        const path = `${name}.csproj`
        write(path, project())
        const { Items } = JSON.parse(
          run('dotnet', ['msbuild', path, '-getItem:Compile'])
        )
        const compiled = Items.Compile.map(({ FullPath }) => basename(FullPath))
        assert.deepEqual(compiled.sort(), include ? helpers : [], path)
      }
    }
  )

  test(
    `${engine}: database pins follow the role and selected engine`,
    { skip },
    (t) => {
      const { write, run, read } = installDatabase(t)
      const versions = (name, body = '') => {
        const path = `${name}.csproj`
        write(path, `<Project Sdk="Microsoft.NET.Sdk">${body}</Project>`)
        const { Items } = JSON.parse(
          run('dotnet', ['msbuild', path, '-getItem:PackageVersion'])
        )
        return Items.PackageVersion.filter(({ Identity }) =>
          /^(Npgsql|Microsoft\.Data\.SqlClient|Testcontainers\..*|Respawn|TUnit\.AspNetCore)$/.test(
            Identity
          )
        )
      }
      assert.deepEqual(versions('Shop'), [])
      assert.deepEqual(versions('Shop.UnitTests'), [])
      assert.deepEqual(
        versions(
          'Old.ApiTests',
          '<PropertyGroup><TestRole>custom</TestRole></PropertyGroup>'
        ),
        []
      )
      for (const name of ['Shop.IntegrationTests', 'Shop.ApiTests']) {
        assert.deepEqual(
          versions(name)
            .map(({ Identity }) => Identity)
            .sort(),
          [driver, container, 'Respawn', 'TUnit.AspNetCore'].sort()
        )
      }
      write(
        'Directory.Packages.props',
        read('Directory.Packages.props').replace(
          '</ItemGroup>',
          `<PackageVersion Include="${driver}" Version="8.0.0" /></ItemGroup>`
        )
      )
      assert.deepEqual(
        versions('Shop.ApiTests')
          .filter(({ Identity }) => Identity === driver)
          .map(({ Version }) => Version),
        ['8.0.0']
      )
    }
  )

  test(
    `${engine}: the C# helpers compile without implicit usings`,
    { skip },
    (t) => {
      const { write, run } = installDatabase(t)
      write('tests/Shop.IntegrationTests.csproj', project())
      run('dotnet', [
        'build',
        'tests/Shop.IntegrationTests.csproj',
        '-p:ImplicitUsings=disable'
      ])
    }
  )
}

test(
  'a rival cannot rent a database during async disposal',
  { skip: skipContainers },
  (t) => {
    const repository = fixture(t)
    const { install, write, run, task } = repository
    install('dotnet-integration-tests', 'testDatabase=postgresql')
    install('dotnet-tools')
    addSchema(repository)
    write(
      'src/Shop.Web/Shop.Web.csproj',
      '<Project Sdk="Microsoft.NET.Sdk.Web" />'
    )
    write(
      'src/Shop.Web/Program.cs',
      `var app = WebApplication.CreateBuilder(args).Build();
app.Run();

public partial class Program;
`
    )
    write(
      'tests/Shop.ApiTests/Shop.ApiTests.csproj',
      project(['src/Shop.Web/Shop.Web.csproj'])
    )
    write('tests/Shop.IntegrationTests/Shop.IntegrationTests.csproj', project())
    write(
      'tests/Shop.ApiTests/ShopSchema.cs',
      repository.read('tests/Shop.IntegrationTests/ShopSchema.cs')
    )
    write(
      'tests/Shop.ApiTests/ShopFactory.cs',
      `using TUnit.AspNetCore;

namespace Shop.ApiTests;

public class ShopFactory : TestWebApplicationFactory<Program>;
`
    )
    for (const [role, base] of [
      ['Integration', 'DatabaseTest<ShopSchema>'],
      ['Api', 'DatabaseApiTest<ShopFactory, Program, ShopSchema>']
    ]) {
      // One test per process: the only possible free lease is this test's.
      write(
        `tests/Shop.${role}Tests/LeaseTests.cs`,
        `using IntegrationTesting;
using Shop.IntegrationTests;

namespace Shop.${role}Tests;

public sealed class LeaseTests : ${base}, IAsyncDisposable
{
    [Test]
    public async Task Has_a_database() => await Assert.That(ConnectionString).IsNotEmpty();

    public async ValueTask DisposeAsync()
    {
        var rival = await Databases.RentAsync<ShopSchema>(CancellationToken.None);
        try
        {
            var reused = string.Equals(rival, ConnectionString, StringComparison.Ordinal);
            await File.WriteAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "lease.txt"),
                reused ? "reused" : "exclusive",
                CancellationToken.None
            );
        }
        finally
        {
            Databases.Return<ShopSchema>(rival);
        }
    }
}
`
      )
    }
    run('dotnet', ['tool', 'restore'])
    run('dotnet', ['csharpier', 'format', 'src', 'tests'])
    const output = task()
    for (const role of ['Integration', 'Api']) {
      assert.match(output, new RegExp(`Shop\\.${role}Tests\\.dll.* passed`))
    }
    // A disposal error may be logged after the test has already passed. Require
    // evidence that both disposers ran and got a different database.
    assert.deepEqual(
      ['Integration', 'Api'].map((role) =>
        repository.read(`tests/Shop.${role}Tests/bin/Debug/net10.0/lease.txt`)
      ),
      ['exclusive', 'exclusive']
    )
  }
)

test(
  'every role runs next to the starter and the .NET repository pack',
  { skip: skipContainers },
  (t) => {
    const repository = fixture(t)
    const { run, write, read, exists, remove, install, task } = repository
    install('starter-repository', 'projectName=Shop')
    install('dotnet-repository')
    install(composite, 'tier=advanced', 'testDatabase=postgresql')
    assert.match(task(), /There is no \.NET test project/)

    // The application owns its database driver version. Test packages cannot pin it.
    write(
      'Directory.Packages.props',
      read('Directory.Packages.props').replace(
        '</ItemGroup>',
        '<PackageVersion Include="Npgsql" Version="10.0.4" /></ItemGroup>'
      )
    )
    addShop(repository)
    addDatabaseTests(repository)
    write(
      'src/Shop.Web/Shop.Web.csproj',
      `<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <NoWarn>$(NoWarn);CA2007;MA0004</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Npgsql" />
    <ProjectReference Include="../Shop/Shop.csproj" />
  </ItemGroup>
</Project>
`
    )
    // Reads the setting before the host is built, as many applications do.
    write(
      'src/Shop.Web/Program.cs',
      `using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var database = builder.Configuration.GetConnectionString("Default");
var app = builder.Build();
app.MapPost(
    "/orders",
    async (CancellationToken cancellationToken) =>
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "INSERT INTO orders VALUES (1); SELECT count(*) FROM orders",
            connection
        );
        return await command.ExecuteScalarAsync(cancellationToken);
    }
);
await app.RunAsync();

public partial class Program;
`
    )
    write(
      'tests/Shop.ApiTests/Shop.ApiTests.csproj',
      `<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Compile Include="../Shop.IntegrationTests/ShopSchema.cs" />
    <ProjectReference Include="../../src/Shop.Web/Shop.Web.csproj" />
  </ItemGroup>
</Project>
`
    )
    write(
      'tests/Shop.ApiTests/ShopFactory.cs',
      `using TUnit.AspNetCore;

namespace Shop.ApiTests;

public class ShopFactory : TestWebApplicationFactory<Program>;
`
    )
    write(
      'tests/Shop.ApiTests/OrderApiTests.cs',
      `using IntegrationTesting;
using Shop.IntegrationTests;

namespace Shop.ApiTests;

public class OrderApiTests : DatabaseApiTest<ShopFactory, Program, ShopSchema>
{
    [Test]
    [Repeat(3)]
    [NotInParallel]
    public async Task The_first_order_is_stored(CancellationToken cancellationToken)
    {
        using var client = Factory.CreateClient();

        using var response = await client.PostAsync(
            new Uri("/orders", UriKind.Relative),
            null,
            cancellationToken
        );

        await Assert
            .That(await response.Content.ReadAsStringAsync(cancellationToken))
            .IsEqualTo("1");
        await Assert.That(ConnectionString).Contains("test_1");
    }
}
`
    )
    write(
      'tests/Shop.ArchitectureTests/Shop.ArchitectureTests.csproj',
      project(['src/Shop/Shop.csproj'])
    )
    write(
      'tests/Shop.ArchitectureTests/LayerTests.cs',
      `using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using ArchUnitNET.TUnit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Shop.ArchitectureTests;

public class LayerTests
{
    private static readonly Architecture Shop = new ArchLoader()
        .LoadAssemblies(typeof(Price).Assembly, typeof(HttpClient).Assembly)
        .Build();

    [Test]
    public void The_domain_does_not_use_http() =>
        Types()
            .That()
            .ResideInNamespace("Shop")
            .Should()
            .NotDependOnAny(Types().That().ResideInNamespace("System.Net.Http"))
            .Check(Shop);
}
`
    )

    // The files of the packs pass the formatter, and everything builds with the
    // analyzers of the .NET repository pack.
    run('dotnet', ['tool', 'restore'])
    run('dotnet', ['csharpier', 'format', 'src', 'tests'])
    run('dotnet', ['csharpier', 'check', 'eng'])
    const output = task()
    for (const name of [
      'UnitTests',
      'IntegrationTests',
      'ApiTests',
      'ArchitectureTests'
    ]) {
      assert.match(output, new RegExp(`Shop\\.${name}\\.dll.* passed`), output)
    }
    assert.match(output, /Shop\.UnitTests +Shop +100\.0 % +75\.0 %/)
    assert.match(output, /Shop\.ApiTests +Shop\.Web +100\.0 %/)
    assert.ok(exists('tests/Shop.UnitTests/packages.lock.json'))
    assert.doesNotMatch(
      run('git', ['status', '--porcelain', '--untracked-files=all']),
      /artifacts\/|\/bin\/|\/obj\//
    )

    // The locked restore of a pipeline accepts the lock files.
    const only = (roles, options = {}) =>
      task({ ...options, env: { TEST_DOTNET_ROLES: roles, ...options.env } })
    const pipeline = only('unit,architecture', { env: { CI: 'true' } })
    assert.doesNotMatch(pipeline, /Shop\.(ApiTests|IntegrationTests)\.dll/)

    assert.match(only('e2e', { fails: true }), /The roles are: unit/)

    // A test that fails and a broken rule fail the task, after all projects ran.
    const price = read('src/Shop/Price.cs')
    write(
      'src/Shop/Price.cs',
      price
        .replace('0.9m', '0.8m')
        .replace(
          'public static class Price\n{',
          'public static class Price\n{\n    public static HttpClient Client { get; } = new();\n'
        )
    )
    const broken = only('unit,architecture', { fails: true })
    assert.match(
      broken,
      /failed: .*ArchitectureTests\.csproj, .*UnitTests\.csproj/
    )
    write('src/Shop/Price.cs', price)

    // Changes that no test notices do not fail the mutation run.
    const mutation = (options) =>
      run(
        'pwsh',
        [
          '-NoProfile',
          '-File',
          'eng/testing/mutation-tests.ps1',
          'tests/Shop.UnitTests/Shop.UnitTests.csproj'
        ],
        options
      )
    mutation()
    const report = 'artifacts/mutation/Shop.UnitTests/reports'
    const { files } = JSON.parse(read(`${report}/mutation-report.json`))
    const statuses = Object.values(files).flatMap(({ mutants }) =>
      mutants.map(({ status }) => status)
    )
    assert.ok(statuses.includes('Killed'), String(statuses))
    assert.ok(statuses.includes('Survived'), String(statuses))
    // A failing test is not a failed build, and both fail the run.
    write('src/Shop/Price.cs', price.replace('0.9m', '0.8m'))
    const failing = mutation({ fails: true })
    assert.match(failing, /initial test/i)
    assert.doesNotMatch(failing, /error CS\d+/)
    write('src/Shop/Price.cs', 'broken')
    const unbuildable = mutation({ fails: true })
    assert.match(unbuildable, /error CS\d+/)
    assert.doesNotMatch(unbuildable, /initial test/i)
    write('src/Shop/Price.cs', price)

    // A selected role without a project, and a project without a test, fail.
    remove('tests/Shop.ArchitectureTests')
    assert.match(
      only('architecture', { fails: true }),
      /there is no such test project/
    )
    remove('tests/Shop.UnitTests/PriceTests.cs')
    assert.match(only('unit', { fails: true }), /failed: .*UnitTests/)
  }
)

test('the default database is SQL Server', { skip: skipContainers }, (t) => {
  const repository = fixture(t)
  repository.install('dotnet-tools')
  repository.install('dotnet-integration-tests')
  repository.run('dotnet', ['tool', 'restore'])
  addDatabaseTests(repository)
  repository.run('dotnet', ['csharpier', 'format', 'tests'])
  assert.match(repository.task(), /succeeded: 6/)
})

test('an existing build setup keeps its files and versions', { skip }, (t) => {
  const build = '<Project>\n</Project>\n'
  const packages = `<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="TUnit" Version="1.95.5" />
  </ItemGroup>
  <Import Project="$(MSBuildThisFileDirectory)eng/packages/*.props" />
</Project>
`
  const repository = fixture(t, {
    'Directory.Build.props': build,
    'Directory.Packages.props': packages,
    'stryker-config.json': '{ "stryker-config": { "concurrency": 1 } }\n'
  })
  const { run, write, read, exists, install, uninstall, task } = repository
  install(composite, 'tier=advanced')
  assert.equal(read('Directory.Build.props'), build)
  assert.equal(read('Directory.Packages.props'), packages)
  assert.match(read('stryker-config.json'), /concurrency/)
  assert.deepEqual(JSON.parse(read('global.json')), {
    sdk,
    test: { runner: 'Microsoft.Testing.Platform' }
  })

  // Without the import nothing is wired, and the task says so.
  addShop(repository)
  assert.match(task({ fails: true }), /has no test role\. Import eng\/build/)

  write(
    'Directory.Build.props',
    `<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <Import Project="$(MSBuildThisFileDirectory)eng/build/*.props" />
</Project>
`
  )
  const { Items } = JSON.parse(
    run('dotnet', [
      'msbuild',
      'tests/Shop.UnitTests/Shop.UnitTests.csproj',
      '-getItem:PackageVersion'
    ])
  )
  assert.deepEqual(
    Items.PackageVersion.filter(({ Identity }) => Identity === 'TUnit').map(
      ({ Version }) => Version
    ),
    ['1.95.5']
  )
  assert.match(task(), /succeeded: 2/)

  // A pack that was installed on its own stays with what it needs.
  install('dotnet-coverage')
  uninstall(composite)
  assert.ok(exists('eng/build/dotnet-coverage.props'))
  assert.ok(exists('eng/build/dotnet-testing.props'))
  for (const path of [
    'eng/build/dotnet-integration-tests.props',
    'eng/testing/integration/DatabasePool.cs',
    'eng/build/dotnet-architecture-tests.props',
    'eng/testing/mutation-tests.ps1'
  ]) {
    assert.ok(!exists(path), path)
  }
  assert.match(read('stryker-config.json'), /concurrency/)
  assert.match(task(), /Shop\.UnitTests +Shop +100\.0 % +75\.0 %/)
})
