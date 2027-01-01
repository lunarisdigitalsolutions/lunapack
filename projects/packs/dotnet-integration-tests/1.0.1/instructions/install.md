## Run tests against a real database

Start Docker or a compatible container engine. The tests start the database
themselves, and they fail without the engine. Set `TEST_DATABASE_IMAGE` to use
the database version of your production system.

Write one class that implements `IDatabaseSchema` and creates the tables, and
derive the tests from `DatabaseTest` or `DatabaseApiTest` in the namespace
`IntegrationTesting`. A web project with top-level statements can expose its
entry point to the test project with `public partial class Program;` at the end
of `Program.cs`. Put the application's own driver version in `Directory.Packages.props`.
