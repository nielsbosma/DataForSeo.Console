# DataForSEO CLI

A command-line tool for the [DataForSEO](https://dataforseo.com) v3 API. Every endpoint in
DataForSEO's [OpenAPI spec](https://github.com/dataforseo/OpenApiDocumentation) is a command: SERPs,
keyword data, DataForSEO Labs, backlinks, on-page audits, domain analytics, content analysis,
merchants, apps, businesses and AI optimization, 562 endpoints in all. It is built to be driven by
an LLM agent as well as by people.

## Installation

This tool is not published to NuGet. Build it from source, and the build installs it as the global
`dataforseo` command:

```bash
git clone https://github.com/nielsbosma/DataForSeo.Console.git
```

```bash
dotnet build DataForSeo.Console/src/DataForSeo.Console.csproj
```

Every later build reinstalls it, so `dataforseo` always runs the code you last built.

## Accounts

DataForSEO authenticates every call with your API login (the account's email) and the **API
password** from [API Access](https://app.dataforseo.com/api-access), which is not the dashboard
password. Add an account once:

```bash
dataforseo accounts add acme --login you@example.com          # prompts for the API password
dataforseo accounts add acme-test --login you@example.com --sandbox
```

`add` checks the credentials with a free call to `appendix/user_data` before it stores anything. The
password goes into the OS keystore: DPAPI on Windows, Keychain on macOS, libsecret on Linux. Only
the name, login and sandbox flag are written to `config.yaml`.

`--sandbox` sends the account's calls to `sandbox.dataforseo.com`, which is free and answers with
dummy data in the real response shape. Use it to try a command; never read its numbers as real.

Then name the account on every command:

```bash
dataforseo backlinks summary live -a acme --set target=example.com
```

There is no default account and no `DATAFORSEO_LOGIN` variable. Every call is billed to the account
it runs as, so the account is always explicit.

```bash
dataforseo accounts list [--check]     # --check calls the API once per account and shows the balance
dataforseo accounts test acme          # who the credentials belong to, and the balance
dataforseo accounts remove acme        # deletes the stored password from this machine
```

| Variable | Effect |
| --- | --- |
| `DATAFORSEO_CONFIG_DIR` | Overrides where `config.yaml` and the secret store live |
| `DATAFORSEO_SECRET_STORE` | Forces a backend: `dpapi`, `keychain`, `libsecret`, `plaintext` |
| `DATAFORSEO_ALLOW_PLAINTEXT_STORE=1` | Permits a 0600 file where no OS keystore exists |

## Usage

The command is the API path, with `/` as a space and `_` as `-`. The snake_case spelling works too,
so a path copied from the docs can be typed as it is. Ids and country codes are positional:

| API path | Command |
| --- | --- |
| `POST /v3/serp/google/organic/live/advanced` | `dataforseo serp google organic live advanced` |
| `GET /v3/serp/google/organic/task_get/advanced/{id}` | `dataforseo serp google organic task-get advanced <ID>` |
| `GET /v3/serp/google/locations/{country}` | `dataforseo serp google locations [COUNTRY]` |
| `POST /v3/dataforseo_labs/google/ranked_keywords/live` | `dataforseo labs google ranked-keywords live` |
| `POST /v3/on_page/content_parsing` | `dataforseo on-page content-parsing run` |

The last row is the one exception: a path that is also the prefix of other paths
(`on_page/content_parsing/live`) gets a `run` subcommand.

| Command | Endpoints | What it covers |
| --- | --- | --- |
| `serp` | 183 | Live and queued search results from Google, Bing, YouTube, Yahoo, Baidu, Naver, Seznam |
| `keywords-data` | 66 | Search volume and keyword ideas from Google Ads, Bing, Google Trends, clickstream |
| `ai-optimization` | 54 | LLM responses, LLM scrapers, AI keyword data and LLM mentions |
| `business-data` | 53 | Google Business profiles, reviews, hotels, Trustpilot and Tripadvisor |
| `dataforseo-labs` (or `labs`) | 48 | Keyword research, ranked keywords, competitors and traffic from DataForSEO's database |
| `merchant` | 38 | Google Shopping and Amazon products, sellers and ASINs |
| `app-data` | 35 | Google Play and App Store searches, app info, lists and reviews |
| `on-page` | 31 | Crawl a site and audit its pages, Lighthouse, instant page checks |
| `backlinks` | 24 | Backlinks, referring domains, anchors and link metrics |
| `domain-analytics` | 14 | Technologies a site uses, and WHOIS data |
| `content-analysis` | 11 | Citations, sentiment and trends across the web |
| `appendix` | 5 | Account usage and balance, status, error codes, webhooks |

Other commands:

| Command | Description |
| --- | --- |
| `endpoints [PREFIX] [--search ...]` | List or search the endpoints (local, free) |
| `describe <command or path>` | An endpoint's fields, types, required flags, docs link and an example command (local, free) |
| `api get\|post <path>` | Call any v3 path directly |
| `agent-readme` | The operating manual for an LLM agent |

### Finding an endpoint

```bash
dataforseo endpoints --search "search volume"
dataforseo endpoints backlinks
dataforseo describe labs google keyword-ideas live
dataforseo describe serp/google/organic/live/advanced --brief
```

### Calling one

```bash
dataforseo serp google organic live advanced -a acme \
    --set keyword="coffee beans" --set location_code=2840 --set language_code=en
dataforseo labs google keyword-ideas live -a acme --set keywords=coffee,espresso --set location_name="United States" --result
dataforseo keywords-data google-ads search-volume live -a acme --data @tasks.json
```

A POST body is an array of tasks. `--data` takes one task object or an array of up to 100 (inline
JSON, `@file.json`, or `-` for stdin), and each `--set field=value` sets a field on every task.
`--set` is typed from the endpoint's schema: `location_code=2840` is sent as a number,
`calculate_rectangles=true` as a boolean, and `keywords=a,b,c` as an array. `--set field:=json` sends
raw JSON. Unknown fields and missing required fields are refused before anything is sent. In
PowerShell, use `--data @file.json` to avoid quoting problems.

| Option | Effect |
| --- | --- |
| `--dry-run` | Print the request instead of sending it (no account needed) |
| `--result` | Print only the merged `tasks[].result` lists, not the whole envelope |
| `--query key=value` | Add a query parameter, e.g. `resolve_goto_urls=true` on `task-get` |
| `--timeout <seconds>` | Default 300; live endpoints can take minutes |
| `--json` | Raw JSON instead of YAML |

### Live or queued

```bash
dataforseo serp google organic task-post -a acme --set keyword=coffee --set location_code=2840
dataforseo serp google organic tasks-ready -a acme
dataforseo serp google organic task-get advanced <ID> -a acme
```

The queue is cheaper than `live`. `task-get` on a task that is not finished exits with code 9
(`pending`).

## Notes on behaviour

**Calls cost money.** `live`, `task-post` and most other POST endpoints are billed per task; the
response's `cost` field says what a call cost. `tasks-ready`, `task-get`, `locations`, `languages` and
`appendix user-data` are free. `describe` quotes DataForSEO's note on fields that raise the price,
such as a `depth` above 10.

**Success is read from the body.** DataForSEO answers almost everything with HTTP 200 and reports the
outcome in `status_code`, on the request and on each task. When every task fails, the CLI fails with
the first task's status. When only some fail, it prints the response and lists the failures on stderr.

**Rate limits are retried.** HTTP 429 and DataForSEO's 40202 (per minute) and 40209 (simultaneous)
are retried four times with backoff.

## Driving this from an agent

```bash
dataforseo agent-readme           # the operating manual, as markdown
dataforseo agent-readme --json    # the same rules, APIs and exit codes as data
```

Errors print a YAML (or JSON) envelope on stderr with a stable `code`, and the exit status matches
it:

| Exit status | Code | DataForSEO status codes |
| --- | --- | --- |
| `1` | error | anything unclassified |
| `2` | network | 5xxxx, 40101, 40103, 40107, timeouts |
| `3` | auth_required | 40100, 40104, 40201, 40207 |
| `4` | not_found | 404xx, 40102 (no results), 40105 |
| `5` | rate_limited | 40202, 40205, 40206, 40209 |
| `6` | invalid_input | other 4xxxx, and the CLI's own checks |
| `7` | no_account | |
| `8` | payment_required | 40200, 40203, 40210 |
| `9` | pending | 40601, 40602 |

DataForSEO's own message and status code are in `error` and `detail`. When a specific step fixes the
problem, the envelope also carries `remediation`.

## Updating the endpoint list

The commands are generated from `src/Catalog/endpoints.json`, which is generated from DataForSEO's
OpenAPI spec:

```bash
dotnet run tools/GenerateCatalog.cs
```

Run it from the repo root, then rebuild. See [AGENTS.md](AGENTS.md).
