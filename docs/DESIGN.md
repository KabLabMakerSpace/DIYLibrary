# DIYLibrary design

DIYLibrary is the self-service lending kiosk for the KabLab MakerSpace. A member scans a barcode membership card, sets an RFID-tagged book on the reader, and the kiosk borrows or returns that copy. The machine is a Raspberry Pi 5 with a 7" touchscreen, running the ASP.NET Core app under systemd and Chromium in kiosk mode.

This document is the design behind the scaffold in this repository. The [README](../README.md) is the product spec; where they disagree, the README's data model and kiosk flow win and this document should be updated to match.

## Goals

- A member can borrow and return a book at the kiosk with no staff present.
- The catalog, loans, and audit trail live in a SQLite file on the Pi, so the kiosk works when the building network is down.
- Staff can manage members, books, and open loans from the kiosk or another device on the LAN, behind a PIN.
- Every scan produces an obvious result: what happened, to which book, and what the member can do next.
- The same codebase runs on a developer laptop and on the Pi. Hardware that is not present degrades to the keyboard-wedge path instead of taking the kiosk down.

## Non-goals

- A public internet catalog, user accounts, or a multi-branch library system.
- Entity Framework, a separate database server, or a client-side SPA.
- Guaranteed email delivery, a receipt printer, or a checkout camera in this scaffold. Those are hosted-service and hardware seams with explicit TODOs.
- Serving the admin area on the public internet.

## Users and use cases

| User | What they are trying to do | How the kiosk responds |
| --- | --- | --- |
| Member | Check out a book on the way to a bench | Scan `M-…` card, then the book tag. The screen shows the title and the due date. |
| Member | Return a book they already have | Scan the card, then the same tag. The loan closes and the screen says it was returned. |
| Member | Borrow several books in one visit | Stay signed in and scan each tag. Each scan is its own borrow or return. |
| Member | Undo a scan they did not mean | Tap **Undo** once. That reverses only the last checkout or return. |
| Member | Walk away | After 30 seconds with no touch or scan, the session ends and the idle screen returns. |
| Librarian | Add a member or a tagged copy | Open **Staff**, enter the PIN, and use the forms. |
| Librarian | See what is overdue, or close a loan when a tag will not read | The loans page lists open loans and can mark one returned. |
| Operator | Keep a copy of the database and remind people about overdue books | Nightly hosted services snapshot SQLite and count overdue loans. |

Membership cards use an `M-` prefix so the kiosk can tell a card from a book tag without a mode switch. Book tags are 13.56 MHz UIDs (or an ISBN from the same barcode scanner).

## Hardware

The kiosk is a single appliance. Preferred input devices all pretend to be a USB keyboard, so a developer laptop can run the same flow by typing into the scan field.

| Part | Role | Notes |
| --- | --- | --- |
| Raspberry Pi 5, 4 GB or more | Host | 64-bit Raspberry Pi OS, linux-arm64 |
| Raspberry Pi Touch Display 2, 7" | Kiosk screen | 720×1280 native; the UI is aimed at landscape 1280×720 and still usable at 800×480 |
| Case or kiosk stand | Holds the display at the bench | Nothing in software assumes a particular stand |
| USB barcode scanner, keyboard emulation | Member cards and ISBNs | Code 128 or QR. Program it with an Enter suffix and no prefix |
| HF RFID reader, 13.56 MHz | Book tags | Preferred: USB keyboard-emulation reader. Alternate: RC522 or PN532 on SPI or I²C |
| RFID stickers | One tag per copy | ISO 15693 (ICODE SLIX) or NTAG213, inside the back cover |
| microSD 64 GB+ or NVMe | OS and the SQLite file | NVMe is preferred; the database is a small file either way |
| Optional thermal printer | Due-date slips | Not driven by this scaffold |
| Optional Camera Module 3 | Checkout snapshot | Not driven by this scaffold |

Keyboard-wedge readers are the default (`Library:RfidMode` = `Keyboard`). `Mfrc522` and `Pn532` are accepted in configuration for the GPIO path. That path is a hosted service with a TODO; it does not open a device yet, so a missing HAT cannot crash startup.

## Architecture

### System context

```mermaid
C4Context
    title System context for DIYLibrary

    Person(member, "Library Member", "Borrows and returns books at the kiosk")
    Person(admin, "Librarian", "Manages the catalog, members, and loans")

    System(kiosk, "DIYLibrary", "Self-service lending kiosk on a Raspberry Pi 5")

    System_Ext(openlib, "Open Library", "ISBN metadata and cover images")
    System_Ext(smtp, "Email provider", "Overdue reminders")
    System_Ext(backup, "Backup target", "USB drive or a folder on the Pi")

    Rel(member, kiosk, "Scans a card and book tags")
    Rel(admin, kiosk, "Manages the library over the LAN")
    Rel(kiosk, openlib, "Looks up ISBNs", "HTTPS")
    Rel(kiosk, smtp, "Sends overdue reminders", "SMTP")
    Rel(kiosk, backup, "Copies the database nightly")
```

### Containers

The Pi runs one web process. Chromium is a separate OS process. Background work is hosted services inside the web process, not a second deployable.

```mermaid
C4Container
    title Container diagram for DIYLibrary

    Person(member, "Library Member", "Borrows and returns books at the kiosk")
    Person(admin, "Librarian / Admin", "Manages books, members, and loans")

    System_Boundary(pi, "Raspberry Pi 5 Kiosk") {
        Container(kiosk, "Kiosk UI", "Chromium kiosk mode, Razor views, JavaScript", "Full-screen touch interface for checkout and return")
        Container(web, "DIYLibrary Web App", ".NET 10, ASP.NET Core MVC", "Kiosk and Admin controllers, loan rules, book import")
        Container(worker, "Background Services", ".NET 10 hosted services", "RFID reader polling, overdue reminders, nightly backups")
        ContainerDb(db, "Library Database", "SQLite via Dapper", "Members, books, loans, and audit events")
    }

    System_Ext(barcode, "USB Barcode Scanner", "Reads membership cards and ISBNs as keyboard input")
    System_Ext(rfid, "HF RFID Reader", "Reads book tags over USB HID or SPI/I2C")
    System_Ext(openlib, "Open Library API", "Book metadata and cover images")
    System_Ext(smtp, "Email Service", "SMTP for overdue reminders")
    System_Ext(backup, "Backup Target", "USB drive or a local folder")

    Rel(member, kiosk, "Scans card, taps books", "Touch")
    Rel(admin, web, "Manages library", "HTTP over LAN")
    Rel(barcode, kiosk, "Card and ISBN scans", "USB HID")
    Rel(rfid, kiosk, "Tag IDs", "USB HID")
    Rel(rfid, worker, "Tag IDs", "SPI/I2C")
    Rel(kiosk, web, "Posts scans, renders views", "HTTP, SignalR")
    Rel(worker, web, "Pushes tag reads", "SignalR")
    Rel(web, db, "Reads and writes", "Dapper/SQL")
    Rel(worker, db, "Reads loans, writes backups", "Dapper/SQL")
    Rel(web, openlib, "Looks up ISBNs", "HTTPS/JSON")
    Rel(worker, smtp, "Sends reminders", "SMTP")
    Rel(worker, backup, "Copies database nightly", "SQLite backup API")
```

### Request path

```mermaid
flowchart LR
    wedge["USB keyboard wedge"] --> page["scan.js"]
    gpio["RfidReaderService"] --> hub["RfidHub"]
    hub --> page
    page --> kiosk["KioskController"]
    kiosk --> loans["LoanService"]
    loans --> repos["Dapper repositories"]
    repos --> db[("SQLite")]
    staff["Admin controllers"] --> repos
```

## Component responsibilities

| Piece | Responsibility |
| --- | --- |
| `KioskController` | Idle screen, card sign-in, scan posting, one-step undo, 30 second session, confirmation copy |
| `Views/Kiosk` and `wwwroot/css/kiosk.css` | Touch layout: large type, 64px targets, a scan field that stays on screen |
| `wwwroot/js/scan.js` | Captures keyboard-wedge bursts that end in Enter, posts them, listens for SignalR `tagRead`, resets the idle timer, plays a short tone |
| `BooksController`, `MembersController`, `LoansController` | Small HTTP endpoints. Lookups return title and name, not email or phone. Loan toggle requires the kiosk session and an `X-DIYLibrary: 1` header |
| `Areas/Admin` | PIN login, catalog and member forms, open-loan list, staff return |
| `LoanService` | Borrow/return toggle, copy choice when an ISBN matches several books, undo, staff force-return |
| `Data/*Repository` | Explicit SQL with Dapper. Checkout, return, and undo run in one SQLite transaction with the matching audit event |
| `MigrationRunner` | Applies embedded `Data/Migrations/*.sql` in name order and records them in `SchemaVersions` |
| `RfidHub` | SignalR hub. GPIO reads are pushed as `tagRead` so the page can submit them like a wedge scan |
| `RfidReaderService` | Keyboard mode returns immediately. `Mfrc522` / `Pn532` log a TODO and do not open SPI or I²C yet |
| `OpenLibraryClient` | Stub. ISBN import returns "not implemented" so staff type the title by hand |
| `ReminderService` | Wakes at the configured local hour, counts overdue loans, and logs that SMTP sending is still a TODO |
| `BackupService` | Wakes at the configured local hour and writes a consistent SQLite snapshot. Pushing that file to git is a TODO |
| `DevelopmentSeeder` | Inserts the sample members and books when the member table is empty and the environment is Development |

There is no Entity Framework. SQL is visible in the repositories and in the migration files.

## Data model

Dates are stored as ISO 8601 text in UTC. The domain tables match the README.

```mermaid
erDiagram
    MEMBERS ||--o{ LOANS : borrows
    BOOKS ||--o{ LOANS : "is loaned in"
    MEMBERS |o--o{ EVENTS : triggers
    BOOKS |o--o{ EVENTS : involves

    MEMBERS {
        INTEGER Id PK
        TEXT Name
        TEXT CardBarcode UK
        TEXT PinHash
        TEXT Email
        TEXT Phone
        INTEGER IsActive
        TEXT CreatedAt
    }
    BOOKS {
        INTEGER Id PK
        TEXT Isbn
        TEXT Title
        TEXT Author
        TEXT CoverUrl
        INTEGER CopyNumber
        TEXT RfidTagId UK
        TEXT Status
        TEXT AddedAt
    }
    LOANS {
        INTEGER Id PK
        INTEGER BookId FK
        INTEGER MemberId FK
        TEXT CheckedOutAt
        TEXT DueAt
        TEXT ReturnedAt
    }
    EVENTS {
        INTEGER Id PK
        TEXT Timestamp
        TEXT Type
        INTEGER MemberId FK
        INTEGER BookId FK
        TEXT Details
    }
```

`SchemaVersions` is infrastructure, not part of the library model. It records which `.sql` script has been applied so startup can resume after a crash.

### Key SQL constraints

- `Members.CardBarcode` is unique. The app stores it uppercased, so `m-1001` and `M-1001` are the same card.
- `Books.RfidTagId` is unique. Blank tags are stored as NULL, and SQLite allows many NULLs, so untagged copies can exist until a sticker is assigned.
- `Books.Status` is `Available` or `OnLoan`.
- `Loans.BookId` and `Loans.MemberId` are foreign keys. `PRAGMA foreign_keys = ON` is set on every connection.
- A book has at most one open loan. That is a partial unique index, not an application convention:

```sql
CREATE UNIQUE INDEX IX_Loans_OneOpenPerBook
    ON Loans (BookId)
    WHERE ReturnedAt IS NULL;
```

- `ReturnedAt`, when set, must be greater than or equal to `CheckedOutAt`.
- `IsActive` is 0 or 1. Deactivating a member blocks new borrows and leaves existing loans in place.
- An index on open loans by member supports the kiosk's "your loans" list.

Loan writes catch SQLite constraint errors (error code 19) and turn them into a sentence on the kiosk. The index is the backstop if two scans race.

Due dates are `LoanDays` times 24 hours after checkout, default 14. Overdue is decided in the application by comparing instants, not by sorting the text, so offsets cannot fool the comparison. The screen prints the due date in the Pi's local timezone.

Undo of a checkout deletes that open loan row and writes an `UndoCheckout` event, so the book does not keep a fake loan. Undo of a return clears `ReturnedAt` only when the book has no newer open loan. Staff force-return keeps the loan row and sets `ReturnedAt`, which is a real return.

`Members.PinHash` is reserved for a future per-person staff login. The kiosk admin PIN is not stored in this table.

## Kiosk UX flow

1. The idle screen says **Scan your card** and shows a scan field. A labeled **Staff** link is visible.
2. A card scan (`M-` plus at least one more character) loads the member's name and open loans. An unknown or inactive card stays on the idle screen with a reason.
3. A book scan toggles that copy. On loan to this member means return. Available means borrow, due `LoanDays` from now. On loan to someone else is an error, not a transfer.
4. The confirmation names the book, shows the cover when the URL is http(s), and offers **Undo**.
5. With no pointer, key, or scan for `KioskTimeoutSeconds` (default 30), the page navigates to logout. The server session uses the same idle timeout. Activity also posts a heartbeat so the session does not expire while someone is only touching the screen.

A book scan before a card scan does not borrow anything. The screen says to scan the card first.

### Borrow

```mermaid
sequenceDiagram
    actor Member
    participant Scanner as USB scanner
    participant Page as Kiosk page
    participant Kiosk as KioskController
    participant Loans as LoanService
    participant DB as SQLite

    Member->>Scanner: Scan membership card
    Scanner->>Page: Keys M-1001 then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>DB: Find member by card barcode
    Kiosk-->>Page: Hello, and the open loans
    Member->>Scanner: Set a book on the reader
    Scanner->>Page: Tag id then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>Loans: Toggle(member, tag)
    Loans->>DB: No open loan for this book
    Loans->>DB: Insert loan, mark book OnLoan, write Checkout
    Kiosk-->>Page: Borrowed, with the due date and Undo
```

### Return

```mermaid
sequenceDiagram
    actor Member
    participant Scanner as USB scanner
    participant Page as Kiosk page
    participant Kiosk as KioskController
    participant Loans as LoanService
    participant DB as SQLite

    Member->>Scanner: Scan membership card
    Scanner->>Page: Keys M-1001 then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk-->>Page: Hello, loans include this book
    Member->>Scanner: Set the same book on the reader
    Scanner->>Page: Tag id then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>Loans: Toggle(member, tag)
    Loans->>DB: Open loan belongs to this member
    Loans->>DB: Set ReturnedAt, mark book Available, write Return
    Kiosk-->>Page: Returned. Thank you. Undo is available
```

When an ISBN matches more than one copy, the toggle prefers the copy this member already has out (so the scan returns their copy) and otherwise the available copy with the lowest copy number. If every copy is out to other people, the scan is rejected.

The same tag posted again within 400ms is ignored. That absorbs the extra Enter some wedges emit, without turning one scan into a borrow immediately followed by a return.

## Scanner and RFID input

`wwwroot/js/scan.js` is the wedge listener.

- The scan field is real and focused. A person can type a code and press **Go**. The form posts without JavaScript, so a broken script does not trap the kiosk. JavaScript adds the idle timer, the tone, SignalR, and refocus after a tap.
- Keys that land outside the field are buffered. If they arrive faster than 50ms apart and end in Enter, the script puts that buffer in the field and submits it. That is the keyboard-wedge path when focus has slipped.
- The browser bundle of `@microsoft/signalr` 10 connects to `/hubs/rfid` and submits whatever arrives as `tagRead`. Keyboard mode never sends those events. The GPIO service will, once `Iot.Device.Bindings` (`Mfrc522` or `Pn532`) is wired.
- Scanners should be programmed with an Enter suffix and no prefix. The kiosk trims the code and uppercases it.

Card versus book is a prefix check, not a hidden mode. `M-` followed by more characters is a card. Anything else, after a member is signed in, is a tag or an ISBN. ISBNs may contain hyphens; lookup compares the digits when there are 10 or 13 of them.

## Admin features

`/Admin` is cookie-authenticated.

- Login asks for the staff PIN on a large field. Eight failures in five minutes locks that client address for one minute. Failures are logged without the PIN.
- The overview counts members, books, open loans, and overdue loans, and lists recent audit events.
- Staff can add a book (title, author, ISBN, copy number, RFID, cover URL) and add a member. Member barcodes must start with `M-`.
- Staff can deactivate or reactivate a member. Deactivate is the way to retire a card; rows are not deleted, so loan history stays intact.
- The loans page lists every open loan and can mark one returned when a tag will not scan.
- ISBN lookup on the add-book form calls `OpenLibraryClient`. Today that client is a stub and the page says to type the title by hand.

The development PIN is `1234`, set only in `appsettings.Development.json`. Production startup refuses `Library:Admin:Pin` and requires `Library:Admin:PinHash`.

## Background jobs

All three are `BackgroundService` implementations. They sleep until the next configured local hour (default 02:00) and then run. A crash in one run is logged; the process stays up.

| Service | What it does now | What is still a TODO |
| --- | --- | --- |
| `RfidReaderService` | In `Keyboard` mode, exits. The wedge handles tags | Poll `Mfrc522` on SPI or `Pn532` on I²C via `Iot.Device.Bindings`, then `SendAsync("tagRead", uid)` |
| `ReminderService` | Loads open loans and counts those past due | Group by member email and send through `Library:Smtp`. Do not log bodies or the SMTP password |
| `BackupService` | `SqliteConnection.BackupDatabase` into `Library:Backup:TargetDirectory` as `library-yyyyMMdd-HHmmss.db` | If the target is a git checkout, commit and push |

The backup uses the SQLite online backup API so a writer in the middle of a checkout does not produce a torn file.

## Configuration

`appsettings.json` holds the defaults. `appsettings.Development.json` adds the dev PIN only.

| Key | Default | Meaning |
| --- | --- | --- |
| `Library:DatabasePath` | `data/library.db` | SQLite file. Relative paths are under the content root |
| `Library:LoanDays` | `14` | Length of a new loan |
| `Library:KioskTimeoutSeconds` | `30` | Idle logout. Minimum 5 |
| `Library:RfidMode` | `Keyboard` | `Keyboard`, `Mfrc522`, or `Pn532` |
| `Library:Smtp:*` | empty host, port 587 | Reminder mail. Unused until the TODO is implemented |
| `Library:Backup:TargetDirectory` | `data/backups` | Snapshot folder |
| `Library:Backup:HourLocal` | `2` | Local hour for the snapshot |
| `Library:Reminder:HourLocal` | `2` | Local hour for the overdue pass |
| `Library:Admin:Pin` | empty | Plaintext PIN. Development only |
| `Library:Admin:PinHash` | empty | `pbkdf2-sha256$iterations$salt$hash` |
| `Library:Admin:LanOnly` | `true` | Reject public client addresses on `/Admin` |

Hash a PIN with:

```bash
dotnet run --project src/DIYLibrary.Web -- --hash-pin "your-pin"
```

On a published Pi build, run `/opt/diylibrary/DIYLibrary.Web --hash-pin` instead. Put the line in `Library:Admin:PinHash` and leave `Pin` empty.

Startup validates the options and will not serve traffic with an unknown RFID mode, a non-positive loan length, or a production config that still has a plaintext PIN.

## Deployment on the Pi

1. On a build machine with the .NET 10 SDK:

```bash
dotnet publish src/DIYLibrary.Web -c Release -r linux-arm64 --self-contained true -o publish
```

2. Copy `publish/` and `deploy/` to the Pi.
3. Create `appsettings.Production.json` next to the binary from `deploy/appsettings.Production.example.json`, with a real `PinHash`.
4. `sudo ./deploy/setup.sh /path/to/publish`

`setup.sh` creates a system user `diylibrary`, copies the publish to `/opt/diylibrary` without deleting an existing `data/` directory or an existing production settings file, installs `deploy/diylibrary.service`, and enables it. It also drops `deploy/diylibrary-kiosk.desktop` into the desktop user's autostart. That entry runs `deploy/kiosk-browser.sh`, which waits for `http://localhost:5000/health` and launches `chromium` or `chromium-browser` in kiosk mode. The browser is started with `--incognito` so a password-save bubble cannot cover the staff PIN page.

The service listens on `http://0.0.0.0:5000` so a librarian's laptop on the LAN can open `/Admin`. The kiosk browser uses localhost. TLS is not terminated in this scaffold; see open questions.

`/health` returns `ok` for the browser wait loop and for a future watchdog.

## Security and privacy

- The admin PIN is hashed with PBKDF2-SHA256, 100,000 iterations, a random 16-byte salt, and a fixed-time compare. The stored form is `pbkdf2-sha256$iterations$salt$hash`.
- Production will not boot if `Library:Admin:Pin` is set. That keeps a sample PIN out of a published settings file.
- The admin cookie is HTTP-only, named `DIYLibrary.Admin`, and slides for 8 hours. The kiosk session cookie is separate (`DIYLibrary.Kiosk`) and expires after the idle timeout.
- Login throttling is in memory, per client address: 8 failures per 5 minutes, then a 1 minute lock. The process restart clears it, which is acceptable on a single Pi.
- `LanOnlyAdminMiddleware` allows loopback, RFC1918, link-local, and IPv6 unique-local addresses. Other addresses get 403 before the PIN page. A missing peer address is treated as local because the in-process test host and local sockets do not have one; a TCP client always does.
- Public member lookup returns id, name, and whether the card is active. It does not return email, phone, or `PinHash`. Loan JSON is limited to the signed-in member or a signed-in librarian.
- Audit events store an action and a short detail string. They are for the staff overview, not a surveillance log. The optional camera is out of scope.
- Cover images are loaded only from `http` and `https` URLs.
- SMTP passwords and PINs are not written to logs.
- The database file should be readable by the `diylibrary` user and not served as a static file. It lives under `data/`, which is gitignored.

The kiosk itself is a shared screen. The previous member's loans disappear on logout, and the idle page does not list other people's names.

## Error handling and UX principles

The interaction follows Don Norman's *The Design of Everyday Things*: people make slips, so the system should show its state, offer a way back, and avoid secret modes.

- **Feedback.** Every scan ends in a banner. Success and failure use text, a border, and a different tone (high for success, low for an error). Color is not the only signal: overdue loans say "Overdue".
- **Signifiers.** The scan field is labeled "Scan your membership card" or "Set a book on the reader". Buttons say **Go**, **Undo**, **Log out**, and **Staff**. Targets are at least 64px, which is a finger on a 7" panel.
- **Mapping.** The physical order is the screen order: card first, then the book on the reader. The heading changes from "Scan your card" to "Hello, {name}" so the signed-in state is not a hidden mode.
- **Constraints.** The `M-` prefix, the one-open-loan index, and the "checked out to another member" message stop states the catalog cannot represent. The PIN and the LAN check constrain staff tools.
- **Undo.** One **Undo** reverses the last checkout or the last return. A second undo is not offered, which keeps the conceptual model to a single slip.
- **Error recovery.** Unknown cards, inactive cards, unknown tags, and books on loan to someone else each have their own sentence and a next step ("ask a librarian"). Staff can still close a loan from the admin list when the tag fails.
- **No hidden modes.** There is no scan mode to toggle. The same field takes cards and tags. Staff tools are a visible link, not a gesture. The page works, more slowly, with JavaScript disabled: autofocus plus Enter still posts the form. The idle timer needs JavaScript; the server session expires on its own if that script never runs.
- **Forcing functions.** A book scan does nothing useful until a card scan has started a session. Production will not start with a plaintext admin PIN.

Unexpected exceptions in Production render a short kiosk error page with a request id and a way back to the idle screen. Development uses the developer exception page.

## Testing strategy

Tests are xUnit in `tests/DIYLibrary.Tests`. They use real SQLite files in a temp directory, the embedded migration, and Dapper. They do not mock the database, because the partial unique index is the rule we care about.

- `LoanServiceTests` cover borrow and return, the 14 day due instant, ISBN lookup, two copies of one ISBN, a second member blocked from an open loan, inactive members, unknown tags, undo of checkout and return, staff force-return, and a raw second insert that must hit SQLite constraint 19.
- `LanAccessTests` cover private versus public addresses and a middleware rejection of a public client.
- `KioskFlowTests` boots the app with `WebApplicationFactory`, seeds the development catalog, and drives the antiforgery form: card scan, borrow, return, unknown card, and staff PIN login.

`dotnet test DIYLibrary.slnx` is the check that CI runs on every push and pull request (`.github/workflows/ci.yml`, .NET 10 SDK).

What is not covered yet: GPIO hardware, SMTP, the Open Library HTTP call, Chromium on a real panel, and the systemd unit. Those need a Pi or a fake device seam. The GPIO and mail paths are stubs so the unit tests do not require them.

## Roadmap

The README phases stay the product sequence. This scaffold lands the core of phases 1–3 and the scheduling shells of phase 4.

| Phase | README goal | In this scaffold |
| --- | --- | --- |
| 1 | Card scan, RFID scan, borrow and return, Dapper and SQLite | Done for keyboard-wedge tags and ISBNs, including the partial unique index. GPIO polling is a TODO |
| 2 | Touch kiosk UI and Chromium kiosk mode | Touch views, idle logout, and `deploy/` kiosk autostart are in place. Confirm on a real 7" panel |
| 3 | Admin area and Open Library import | Admin PIN, catalog, members, and loans are in place. Open Library is a stub |
| 4 | Overdue reminders, nightly backups, receipt printer, camera | Backup snapshot and the reminder schedule exist. SMTP send, printer, and camera do not |

## Open questions

- Should any signed-in member be able to return a book, or only the member who borrowed it? Today only the borrower can return it at the kiosk. Staff can close any open loan.
- Is a shared staff PIN enough, or should `Members.PinHash` become per-librarian login?
- Do we terminate TLS on the Pi (a local certificate, Caddy, or similar) before the admin cookie should be marked Secure? The service is HTTP on the LAN for now.
- Should due dates be calendar days at local closing time instead of 14 × 24 hours from the scan?
- Should cover images be cached on disk so the confirmation still shows a cover when the building network is down?
- Which 13.56 MHz reader will the space actually buy? The software default is a USB keyboard wedge. RC522 and PN532 stay behind `Library:RfidMode` until one is on the bench.
- Is the backup target a folder, a USB stick, or a private git repo? The snapshot writer is done; the git push is not.
- Do we need `Lost` or `Damaged` as book statuses, and do we need renewals?
- What prefix or suffix is the shop scanner already programmed to send, and do we need to strip a check character?
- Are email and phone required for a member, or optional until reminders exist? They are optional today.
