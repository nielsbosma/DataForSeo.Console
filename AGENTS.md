# AGENTS.md

Notes for whoever extends this next.

`DataForSeo.Console` is a .NET 10 global tool (`dataforseo`) over the DataForSEO v3 REST API, built
to be driven by an LLM agent. Its skeleton follows `../Fortnox.Console` and `../Sliplane.Console`:
accounts in the OS keystore, a required `--account`, YAML output by default, and an error envelope
whose `code` doubles as the exit status. Read their AGENTS.md files too; the traps they list apply
here.

The manual that the *agent* reads comes from `dataforseo agent-readme`, in
`src/Commands/AgentReadmeCommand.cs`. Its API table is generated from the catalog.

## Commands

```bash
dotnet build src/DataForSeo.Console.csproj      # also reinstalls the global `dataforseo`
dataforseo <args>
dotnet run tools/GenerateCatalog.cs             # regenerate src/Catalog/endpoints.json from the spec
```

**Every local build reinstalls the global tool**, exactly as in Fortnox.Console: the
`InstallLocalTool` target packs under `0.0.0-local.<utc timestamp>` and runs
`dotnet tool update -g --allow-downgrade`. It is skipped when `CI=true` and with
`-p:SkipLocalInstall=true`.

Test against a throwaway config so real credentials are never touched, and with `--dry-run`, which
needs no account and costs nothing:

```powershell
$env:DATAFORSEO_CONFIG_DIR = "$env:TEMP\dataforseo-test"
$env:DATAFORSEO_SECRET_STORE = "plaintext"   # lets you hand-write secrets.json for a fake account
```

## Layout

```
tools/GenerateCatalog.cs       file-based app: OpenAPI YAML -> src/Catalog/endpoints.json
src/
  Program.cs                   registration: fixed commands, then the catalog tree, recursively
  Catalog/
    endpoints.json             GENERATED. Every endpoint: path, method, summary, params, fields, example, docs
    EndpointCatalog.cs         loads it; builds the command tree; Find() for describe and api
  Commands/
    Endpoints/                 EndpointCommand<TSettings> runs every generated command
    Accounts/                  add, list, test, remove
    EndpointsCommand.cs        list/search the catalog
    DescribeCommand.cs         one endpoint's fields and an example command
    ApiCommand.cs              raw passthrough
  Infrastructure/
    DataForSeoClient.cs        HTTP, Basic auth, status_code checks, retries
    StatusCodes.cs             DataForSEO status code -> ErrorCode (exit status)
    TaskBody.cs                --data / --set -> array of tasks, typed from the schema
    ApiSettings.cs, ErrorOutput.cs, Output.cs, Json.cs, YamlOutput.cs, RequestPath.cs
  Auth/                        AccountResolver, UserData (appendix/user_data)
  Storage/                     as in Fortnox; AccountSecrets holds only the API password
```

## How endpoints work

There is no command class per endpoint. `tools/GenerateCatalog.cs` reads DataForSEO's OpenAPI spec
(https://github.com/dataforseo/OpenApiDocumentation, `openapi_specification.yaml`) and writes
`src/Catalog/endpoints.json`, which is embedded in the assembly. At startup `EndpointCatalog` turns
each path into a tree of URL segments, and `Program.cs` registers one Spectre branch per segment and
one `EndpointCommand<TSettings>` per endpoint, with the `EndpointLeaf` attached through `WithData`.

To pick up new DataForSEO endpoints, regenerate the catalog, rebuild, run the sweep below, and
update the counts in `README.md`. Do not edit `endpoints.json` by hand; fix the generator.

Rules the tree follows:

- **Names**: segment `task_get` becomes command `task-get`, with `task_get` registered as an alias.
  `dataforseo_labs` also has the alias `labs`.
- **Path parameters become the positional argument**, and the settings class decides its name:
  `{id}` is `<ID>` (`IdSettings`), `{country}` is `[COUNTRY]`, `{shop_ad_aclk}` is `<SHOP_AD_ACLK>`.
  A new kind of path parameter makes `EndpointLeaf.Kind` throw at startup: add a settings class for it.
- **`locations` and `locations/{country}` are one command** with an optional `[COUNTRY]`, because
  both map to the same words. `EndpointLeaf.Pick` chooses the path by whether a value was given.
- **A path that is also a prefix** (`on_page/content_parsing` next to `on_page/content_parsing/live`)
  is registered as `run` under the branch (`EndpointCatalog.SelfCommand`). Spectre's
  `SetDefaultCommand` on a branch looked like the answer, but it then mis-parses the default
  command's options (`-s url=x` became "Unknown command 'url=x'", and `--dry-run` was dropped).
- **Help text is Spectre markup**: everything from the spec goes through `Markup.Escape`, or a `[`
  in a description crashes `--help`.

## Things the spec does not say, and how they are handled

- **Required fields are in prose only.** No schema has `required`. The generator reads each
  field's description: "required field" is `yes`, "required field if ..." is `conditional`.
  `TaskBody` refuses a call that lacks a `yes` field.
- **Nested fields are flattened into the task's field list.** In
  `ai_optimization/llm_mentions/multi_target_metrics/live`, `target` is required inside each
  `targets[]` item, but the spec lists it beside the top-level fields. `Endpoint.RequiredFields`
  therefore only enforces a required field when the spec's example also sends it at the top level.
- **Operation descriptions are often boilerplate** ("Description of the fields for sending a
  request:"). The generator then builds the summary from the path (task_get, task_post, live, ...).
- **Docs links** are `https://docs.dataforseo.com/v3/<path without ids>/`, which is right for most
  endpoints but not all. The generator fetches each one and keeps only those that answer 200
  (549 of 562 on 2026-12-18). `--no-docs` skips the check.
- The spec has one YAML scalar `=` (a filter operator in an example) that PyYAML cannot load;
  YamlDotNet reads it fine.

## Invariants

**`--account` is required everywhere that calls the API.** `AccountResolver.Resolve` is the only way
credentials enter the process. Every call is billed to that account, and sandbox accounts return
dummy data, so a default account would bill the wrong client or pass off fake numbers.

**Success is decided from the body.** DataForSEO answers HTTP 200 for most failures. The request's
`status_code` must be 20000; then each task's must be 20000, 20100 (task created) or 40106 (partial
results). If every task failed, the call fails with the first task's status; if only some did, the
response is printed and the failures go to stderr. Keep this in `DataForSeoClient`.

**Exit codes 0-7 mean what they mean in the other .Console tools.** 8 (`payment_required`) and 9
(`pending`) are this tool's own. An agent branches on them, so do not renumber.

**The password never touches `config.yaml`.** It lives in the `AccountSecrets` blob in the keystore.

## DataForSEO API notes

- Auth: HTTP Basic with the login (email) and the API password from
  https://app.dataforseo.com/api-access. There are no tokens. `appendix/user_data` is free and is
  how `accounts add` and `accounts test` verify credentials.
- Sandbox: `https://sandbox.dataforseo.com/v3/`, same credentials, free, dummy data.
- Bodies: every POST takes a JSON array of task objects, up to 100 per call; many endpoints accept
  only one (40000).
- Status codes: https://docs.dataforseo.com/v3/appendix/errors/. The mapping is in `StatusCodes.cs`.
- Rate limits: a per-minute cap on calls (40202) and a cap on simultaneous calls (40209). Both,
  and HTTP 429, are retried four times with backoff.
- Billing: per task, reported as `cost` in each response. `tasks_ready`, `task_get`, locations and
  languages are free.

## Verified

On 2026-12-18:
- Every one of the 562 endpoints runs with `--dry-run --data <the spec's example>` and builds the
  expected method and URL: `dotnet run tools/SweepEndpoints.cs` (after a build). Run it after
  every catalog regeneration.
- Against the live API with bad credentials: `accounts add`, a POST endpoint and `api get` all
  fail with `auth_required` (exit 3) and DataForSEO's 40100 message.

Not yet run with a real account: any successful call, `--result`, task-post/task-get, the sandbox,
or partial task failures. The first real call is the real test; make it against a `--sandbox`
account first.

## Releasing

Like Fortnox.Console, this tool is **not published to NuGet**. It is installed only from source,
through the local build. There is no GitHub Actions workflow: build and test on your own machine.
Do not add one.
