# Transit Lost & Found

Transit Lost & Found helps rail passengers report missing belongings and lets transit staff compare those reports against found inventory. It is Project 11 in the web portfolio. The interface supports Turkish and English and adapts to mobile and desktop.

## Screenshots

| Public found-items board | Staff claim review | Turkish mobile board |
| --- | --- | --- |
| [![English public board](docs/screenshots/public-en.png)](docs/screenshots/public-en.png) | [![Staff review with fictional data](docs/screenshots/staff-review-en.png)](docs/screenshots/staff-review-en.png) | [![Turkish board on mobile](docs/screenshots/public-tr-mobile.png)](docs/screenshots/public-tr-mobile.png) |

## Features

- Browse found items by category and station. Public listings show the category, station, and date.
- Submit a lost-property report with private identifying details. Keep the generated tracking code to check progress.
- Sign in as a staff member to log found property, read reports, and compare private evidence.
- Review candidate matches with the same category and station and a date within three days of the reported loss.
- Approve a claim or close it without a match. Each decision records who made it, the note, and the timestamp.

## Stack and architecture

| Technology | Role |
| --- | --- |
| C# and ASP.NET Core Blazor on .NET 10 LTS | Server-rendered Razor components, enhanced forms, antiforgery, and staff session authentication |
| SQL Server 2025 and Microsoft.Data.SqlClient | Parameterized queries, indexes, uniqueness constraints, and atomic decisions |
| ASP.NET Core Data Protection | Encryption for evidence, claimant email addresses, and audit notes, plus signed expiring form tokens |
| xUnit, Coverlet, Playwright, and axe | Domain and database tests, race-condition tests, coverage checks, and browser accessibility checks |
| Docker Compose and GitHub Actions | Repeatable setup, isolated verification, and branch-specific build artifacts |

```mermaid
flowchart LR
    Visitor["Passenger"] --> Public["Public Blazor pages"]
    Staff["Staff session"] --> Desk["Protected Blazor pages"]
    Public --> Rules["Domain validation and tracking"]
    Desk --> Rules
    Rules --> Store["Parameterized SQL data store"]
    Store --> Protect["Data Protection"]
    Store --> SQL[("SQL Server")]
```

The public board uses a dedicated SQL projection. The tracking query returns only category and status for a 128-bit random code stored as a SHA-256 hash. A signed intake token makes browser retries idempotent. Category, station, date, and report status remain available to the database for filtering and matching.

Claim approval locks and updates the report and the found item in a single transaction, then inserts the audit record. The conflicting transaction rolls back and leaves its report open. Unique indexes provide an additional guarantee that one item cannot back two approvals. Staff must verify identifying details before making a decision. Pickup coordination happens outside the application.

## Database schema

```mermaid
erDiagram
    STAFF_ACCOUNTS ||--o{ CLAIM_DECISIONS : records
    LOST_REPORTS ||--o| CLAIM_DECISIONS : resolves
    FOUND_ITEMS o|--o| CLAIM_DECISIONS : matches
    STAFF_ACCOUNTS {
      int id PK
      string email UK
      string password_hash
    }
    FOUND_ITEMS {
      int id PK
      string category
      string station
      date found_on
      string protected_evidence
      boolean claimed
    }
    LOST_REPORTS {
      int id PK
      binary tracking_hash UK
      string category
      string station
      date lost_on
      string protected_email
      string protected_evidence
      string state
    }
    CLAIM_DECISIONS {
      int id PK
      int report_id FK
      int found_item_id FK
      int staff_id FK
      string decision
      string protected_note
      datetime recorded_at
    }
```

The setup container applies the initial version of the [SQL schema](src/TransitDesk/Data/Schema.sql) under an exclusive lock. It creates the runtime SQL principal with limited permissions and provisions the initial staff account with a password hash. The application container connects as that limited principal. The audit table grants the runtime principal read and insert access.

## Project layout

```text
transit-lost-and-found/
├── .github/workflows/verify.yml
├── docs/screenshots/
├── scripts/
├── src/TransitDesk/
│   ├── Components/
│   ├── Data/
│   ├── Domain/
│   ├── Presentation/
│   ├── wwwroot/
│   └── Program.cs
├── tests/
│   ├── TransitDesk.Tests/
│   └── browser/
├── compose.yml
├── Dockerfile
└── package.json
```

## Local setup

Install Docker with Compose and configure an x86-64 Linux container host with sufficient memory for SQL Server. The Compose configuration uses SQL Server Developer Edition for local development and CI. Node.js 24 or newer is required for browser tests.

From a Bash-compatible terminal, such as Git Bash, generate temporary credentials in a fresh checkout.

```bash
printf 'SQL_ADMIN_PASSWORD=Aa9!%s\nSQL_WEB_PASSWORD=Aa9!%s\nSTAFF_PASSWORD=Aa9!%s\nDEMO_MODE=true\n' "$(openssl rand -hex 24)" "$(openssl rand -hex 24)" "$(openssl rand -hex 24)" > .env
docker compose up --build -d --wait
```

Open the [English workspace](http://127.0.0.1:4197/en) or [Turkish workspace](http://127.0.0.1:4197/tr). In demo mode, choose **Staff desk** and **Explore the staff demo** to review fictional records. You can also sign in with `staff@example.test` and the generated `STAFF_PASSWORD`. Set `STAFF_EMAIL` before initial setup to provision a different account. The one-click demo uses the default fictional staff account.

Docker Compose preserves SQL data and encryption keys in separate named volumes. Back up both to preserve access to protected records. To configure a real hosted instance, disable demo mode, mount the key storage to `TRANSIT_KEYS_PATH`, and provide a dedicated PKCS#12 certificate through `TRANSIT_KEY_CERTIFICATE_PATH` and `TRANSIT_KEY_CERTIFICATE_PASSWORD`. Use a trusted SQL Server certificate, HTTPS at the public endpoint, and secure cookies. The repository’s GitHub Environments record verified builds. The demo runs through local Docker Compose.

## Tests

```bash
npm ci
npx playwright install chromium
docker compose --profile verify run --rm --no-deps --build verify
node scripts/check-coverage.mjs
npm run test:e2e
npm run screenshots
```

The xUnit suite provisions a separate temporary SQL Server database for each test run and enforces 65% line coverage across the domain and data namespace. Playwright verifies the staff authentication boundary, public redaction, mobile localization, desktop accessibility, and the end-to-end claim workflow. Run browser tests against demo data because they create a report and found item. Set `TRANSIT_TEST_URL` to target another running instance.

GitHub Actions verifies pushes to `main`, `dev`, and `test`, uploads the tested container image and coverage result, and records the revision against the matching GitHub Environment.

## Roadmap

- Staff-managed stations and inventory retention schedules.
- Pickup handoff tracking and notifications.
- Cursor pagination for busy stations and multi-depot teams.

## Assets and license

The station photo was created with the built-in image generation tool and is stored at [`src/TransitDesk/wwwroot/images/station.webp`](src/TransitDesk/wwwroot/images/station.webp). DM Sans is bundled under the [SIL Open Font License](src/TransitDesk/wwwroot/fonts/DM-Sans-LICENSE.txt).

<details>
<summary>Station image generation prompt</summary>

> Create a photorealistic editorial landscape photograph for a transit lost-and-found website. A quiet modern Istanbul commuter rail platform as a silver train with muted teal trim waits beside it, photographed from platform level with clean architectural lines, morning sunlight filtering through a large station canopy, and subtle warm reflections on the ground. Two distant softly blurred commuters for scale. Compose for a panoramic dashboard crop, with the front of the train and the visual focus toward the right side. Calm, approachable public-service photography with textured concrete, soft sage reflections, and realistic materials. No visible logos, no readable signs, no text, no watermark.

</details>

The code is released under the [MIT License](LICENSE).
