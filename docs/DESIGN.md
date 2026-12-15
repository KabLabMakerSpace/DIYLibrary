# DIYLibrary design

DIYLibrary is the self-service lending kiosk for the KabLab MakerSpace. A member scans a barcode membership card, sets an RFID-tagged book on the reader, and the kiosk borrows or returns that copy. The machine is a Raspberry Pi 5 with a 7" touchscreen, running the ASP.NET Core app under systemd and Chromium in kiosk mode.

This document is the design behind the scaffold in this repository. The [README](../README.md) is the product spec; where they disagree, the README's data model and kiosk flow win and this document should be updated to match.

## Goals

- A member can borrow and return a book at the kiosk with no staff present.
- The catalog, loans, and audit trail live in a SQLite file on the Pi, so the kiosk works when the building network is down.
- Librarians can manage members, books, and open loans on the kiosk. Scanning a librarian's membership card, or the RFID tag of a book assigned to them, at the kiosk scan field signs them in and shows the librarian menu. A librarian is a member with `IsLibrarian` set. The Pi does not serve that area on the LAN.
- Every scan produces an obvious result: what happened, to which book, and what the member can do next.
- The same codebase runs on a developer laptop and on the Pi. Hardware that is not present degrades to the keyboard-wedge path instead of taking the kiosk down.

## Non-goals

- A public internet catalog, user accounts, or a multi-branch library system.
- Entity Framework, a separate database server, or a client-side SPA.
- Guaranteed email delivery, a receipt printer, or a checkout camera. Overdue email, Open Library import, and GPIO RFID are not implemented.
- Serving the admin area on the public internet.

## Users and use cases

| User | What they are trying to do | How the kiosk responds |
| --- | --- | --- |
| Member | Check out a book on the way to a bench | Scan their card, then the book tag. The screen shows the title and the due date. |
| Member | Return a book they already have | Scan the card, then the same tag. The loan closes and the screen says it was returned. |
| Member | Borrow several books in one visit | Stay signed in and scan each tag. Each scan is its own borrow or return. |
| Member | Undo a scan they did not mean | Tap **Undo** once. That reverses only the last checkout or return. |
| Member | Walk away | After 30 seconds with no touch or scan, the session ends and the idle screen returns. |
| Librarian | Add a member or a tagged copy | Scan their own card, or a book assigned to them, at the kiosk. The librarian menu appears. |
| Librarian | See what is overdue, or close a loan when a tag will not read | The loans page lists open loans and can mark one returned. |
| Operator | Keep a copy of the database and remind people about overdue books | Nightly hosted services snapshot SQLite and count overdue loans. |

A membership card barcode can be any code; the old `M-` prefix is optional. The kiosk tells a card from a book without a mode switch by looking the scan up as a member first and then as a book. A code that starts with `M-` is always treated as a card. Book tags are 13.56 MHz UIDs (or an ISBN from the same barcode scanner). Because members are checked first, the app refuses a member card that matches a book's RFID tag or ISBN, and a book RFID tag or ISBN that matches a member card.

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

Keyboard-wedge readers are the default (`Library:RfidMode` = `Keyboard`). `Mfrc522` and `Pn532` are accepted in configuration, but GPIO reading is not implemented. The hosted service logs that and does not open a device, so a missing HAT cannot crash startup.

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
    librarian["Admin controllers"] --> repos
```

## Component responsibilities

| Piece | Responsibility |
| --- | --- |
| `KioskController` | Idle screen, card sign-in, scan posting, one-step undo, 30 second session, confirmation copy |
| `Views/Kiosk` and `wwwroot/css/kiosk.css` | Touch layout: large type, 64px targets, a scan field that stays on screen |
| `wwwroot/js/scan.js` | Captures keyboard-wedge bursts that end in Enter, posts them, listens for SignalR `tagRead`, resets the idle timer, plays a short tone |
| `BooksController`, `MembersController`, `LoansController` | Librarian-only JSON lookups. They require the admin cookie. The old unauthenticated loan toggle is gone; the kiosk posts scans to `/Kiosk/Scan` |
| Librarian menu | Shown on the kiosk after a librarian card or assigned-book scan. Links to the catalog, members, loans, and overview. There is no separate sign-in screen in the normal flow |
| `LoanService` | Borrow/return toggle, copy choice when an ISBN matches several books, undo, librarian force-return |
| `Data/*Repository` | Explicit SQL with Dapper. Checkout, return, and undo run in one SQLite transaction with the matching audit event |
| `MigrationRunner` | Applies embedded `Data/Migrations/*.sql` in name order and records them in `SchemaVersions` |
| `RfidHub` | SignalR hub. GPIO reads are pushed as `tagRead` so the page can submit them like a wedge scan |
| `RfidReaderService` | Keyboard mode returns immediately. `Mfrc522` / `Pn532` are not implemented and do not open SPI or I²C |
| `OpenLibraryClient` | Not implemented. ISBN import returns nothing, so librarians type the title by hand |
| `ReminderService` | Wakes at the configured local hour and counts overdue loans. Email is not implemented, so it sends nothing |
| `BackupService` | Wakes at the configured local hour and writes a consistent SQLite snapshot. Copying that file to git is not implemented |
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
        TEXT Email
        TEXT Phone
        INTEGER IsActive
        INTEGER IsLibrarian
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
        INTEGER LibrarianMemberId FK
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

- `Members.CardBarcode` is unique. The app stores it uppercased, so `m-1001` and `M-1001` are the same card. It can be any code of up to 64 characters without spaces; `M-` is not required.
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

Undo of a checkout deletes that open loan row and writes an `UndoCheckout` event, so the book does not keep a fake loan. Undo of a return clears `ReturnedAt` only when the book has no newer open loan. Librarian force-return keeps the loan row and sets `ReturnedAt`, which is a real return.

`Members.IsLibrarian` (0 or 1, default 0) marks a member as a librarian. Migration `002_Librarians.sql` adds it and drops the old, never-used `Members.PinHash` column. There is no shared staff PIN.

`Books.LibrarianMemberId` (migration `003_LibrarianBooks.sql`) optionally assigns that copy to one member. Scanning the copy's RFID tag signs that member in only when they are still an active librarian. The ISBN never signs anyone in. A null value means an ordinary catalog copy. An open loan does not make a book a credential: whoever currently has it checked out is not granted librarian tools.

## Kiosk UX flow

1. The checkout screen says **Scan a book** and shows one scan field. It tells librarians to scan their card or an assigned book. There is no separate librarian sign-in page in this flow.
2. A card scan (a code that belongs to a member, or any code that starts with `M-`) loads the member's name and open loans. If that member is an active librarian, the same scan also opens the librarian menu. An unknown or inactive card stays on the screen with a reason and does not open the menu. A card that belongs to a member who is not a librarian does the usual checkout and does not open the menu.
3. A book scan toggles that copy. On loan to this member means return. Available means borrow, due `LoanDays` from now. On loan to someone else is an error, not a transfer.
4. The confirmation names the book, shows the cover when the URL is https on an allowed host, and offers **Undo**.
5. With no pointer, key, or scan for `KioskTimeoutSeconds` (default 30), the page posts logout with the antiforgery token. The server session uses the same idle timeout. Activity also posts a heartbeat so the session does not expire while someone is only touching the screen.

A book scan before a card scan does not borrow anything. It goes into the book bag. If that scan is the RFID tag of a copy assigned to an active librarian, it does not go into the bag: it signs that librarian in and shows the menu. An ISBN, including the ISBN of an assigned copy, stays a normal catalog scan.

### Librarian sign-in from the scan field

```mermaid
sequenceDiagram
    actor Librarian
    participant Scanner as USB scanner
    participant Page as Kiosk page
    participant Kiosk as KioskController
    participant Auth as LibrarianAuthenticator
    participant DB as SQLite

    Librarian->>Scanner: Scan card or assigned book tag
    Scanner->>Page: Keys then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>Auth: FindLibrarianByScan
    Auth->>DB: Card with IsLibrarian, or RFID on Books.LibrarianMemberId
    Auth-->>Kiosk: Active librarian
    Kiosk->>Kiosk: Set admin cookie and kiosk session
    Kiosk-->>Page: Librarian menu plus the kiosk
```

A card for anyone else, an unknown card, an ISBN, or a book that is not assigned to an active librarian skips that cookie. The kiosk then does the usual member or bag behavior.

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

Card versus book is a lookup, not a hidden mode. `M-` followed by more characters is always a card. Any other code is a card when it is a member's barcode, and otherwise a tag or an ISBN. ISBNs may contain hyphens; lookup compares the digits when there are 10 or 13 of them.

## Admin features

`/Admin` is cookie-authenticated.

- Sign-in is a scan at the kiosk, not a separate form. It succeeds for an active member with `IsLibrarian` set, or for the RFID tag of a book assigned to such a member. Failures are logged without the card number or the tag. After 5 unrecognized scans from the same client address (an `M-` code with no member, or any other code that matches no member and no book), card scans are locked, and each further failure doubles the wait, from 30 seconds up to 15 minutes. Book scans that are not librarian credentials keep working during that wait. A successful librarian scan clears the count. `POST /Account/Login` still accepts a librarian card and uses the same lockout, for a posted card; the kiosk does not send people there first.
- The admin cookie carries the member id. Every request rechecks that the member is still active and still a librarian, so removing the flag or deactivating the member ends their session.
- The overview counts members, books, open loans, and overdue loans, and lists recent audit events.
- Librarians can add a book (title, author, ISBN, copy number, RFID, cover URL) and add a member, optionally as a librarian. Member barcodes can be any code without spaces; `M-` is optional.
- Librarians can deactivate or reactivate a member, and make a member a librarian or remove the flag. Deactivate is the way to retire a card; rows are not deleted, so loan history stays intact. The last active librarian cannot be deactivated or lose the flag.
- The loans page lists every open loan and can mark one returned when a tag will not scan.
- ISBN lookup on the add-book form calls `OpenLibraryClient`. Today that client is a stub and the page says to type the title by hand.

In Development the seeder makes Grace Hopper (`M-1002`) a librarian. On a new install, add the first librarian from the command line (see Configuration).

## Background jobs

All three are `BackgroundService` implementations. They sleep until the next configured local hour (default 02:00) and then run. A crash in one run is logged; the process stays up.

| Service | What it does now | Not implemented |
| --- | --- | --- |
| `RfidReaderService` | In `Keyboard` mode, exits. The wedge handles tags | GPIO reading for `Mfrc522` and `Pn532` is not implemented |
| `ReminderService` | Loads open loans and counts those past due | Email is not implemented. Nothing is sent |
| `BackupService` | `SqliteConnection.BackupDatabase` into `Library:Backup:TargetDirectory` as `library-yyyyMMdd-HHmmss.db` | Copying the snapshot to git is not implemented |

The backup uses the SQLite online backup API so a writer in the middle of a checkout does not produce a torn file.

## Configuration

`appsettings.json` holds the defaults. `appsettings.Development.json` only changes logging.

| Key | Default | Meaning |
| --- | --- | --- |
| `Library:DatabasePath` | `data/library.db` | SQLite file. Relative paths are under the content root |
| `Library:LoanDays` | `14` | Length of a new loan |
| `Library:KioskTimeoutSeconds` | `30` | Idle logout. Minimum 5 |
| `Library:RfidMode` | `Keyboard` | `Keyboard`, `Mfrc522`, or `Pn532` |
| `Library:Smtp:*` | empty host, port 587 | Reminder mail settings. Email is not implemented |
| `Library:Covers:AllowedHosts` | `covers.openlibrary.org` | Hosts allowed for https cover downloads |
| `Library:Backup:TargetDirectory` | `data/backups` | Snapshot folder |
| `Library:Backup:HourLocal` | `2` | Local hour for the snapshot |
| `Library:Reminder:HourLocal` | `2` | Local hour for the overdue pass |
| `Library:Admin:LanOnly` | `true` | Reject public client addresses on `/Admin` |

Add or promote a librarian from the command line. It applies migrations, flags the member (and reactivates them), or creates the member when the card is new and a name is given, then exits:

```bash
dotnet run --project DIYLibrary.Web -- --add-librarian 0001 "Full Name"
```

On the Pi, run it as the service user from the install folder: `cd /opt/diylibrary && sudo -u diylibrary ASPNETCORE_ENVIRONMENT=Production ./DIYLibrary.Web --add-librarian 0001 "Full Name"`. Old `Library:Admin:Pin` and `PinHash` settings are ignored and can be deleted. Do not commit `appsettings.Production.json`.

Startup validates the options and will not serve traffic with an unknown RFID mode or a non-positive loan length.

## Deployment on the Pi

1. On a build machine with the .NET 10 SDK:

```bash
dotnet publish DIYLibrary.Web -c Release -r linux-arm64 --self-contained true -o publish
```

2. Copy `publish/` and `deploy/` to the Pi.
3. Create `appsettings.Production.json` next to the binary from `deploy/appsettings.Production.example.json`.
4. `sudo ./deploy/setup.sh /path/to/publish`

`setup.sh` creates a system user `diylibrary`, installs `rsync` when `apt-get` is available, and copies the publish to `/opt/diylibrary` with `rsync --exclude data --exclude appsettings.Production.json`. If `rsync` is missing, the script stops instead of copying over the database or the production settings. It installs `deploy/diylibrary.service` and enables it. It also drops `deploy/diylibrary-kiosk.desktop` into the desktop user's autostart. That entry runs `deploy/kiosk-browser.sh`, which waits for `http://localhost:5000/health` and launches `chromium` or `chromium-browser` in kiosk mode. The browser is started with `--incognito` so a password-save bubble cannot cover the librarian sign-in page.

The service listens on `http://127.0.0.1:5000` only. Chromium on the same Pi still opens the kiosk and the librarian sign-in page. Other machines on the LAN cannot reach admin, so librarian card numbers are not sent in the clear across the network. TLS is not configured, and the app does not redirect to HTTPS or send HSTS. `LanOnlyAdminMiddleware` remains as a second check if the bind address is ever widened: public addresses are rejected, and in Production a missing client address is rejected too.

`/health` returns `ok` for the browser wait loop and for a future watchdog.

## Security and privacy

- A librarian card is a bearer credential: anyone holding a copy of the barcode can open the librarian area at the kiosk. An assigned book's RFID tag is the same kind of credential for that one copy. That trades the shared PIN's secrecy for per-person accountability (each sign-in is logged against the member) and easy revocation (clear the flag, or clear the book assignment). Keep librarian cards and assigned tags out of photos. Replace a lost card by deactivating it. An ISBN is not a credential, because it is printed on the book and can match every copy. A book that is only on loan to a librarian is not a credential either.
- Kiosk logout, including the 30 second idle timeout, also signs out the librarian cookie. A membership card that is not an active librarian signs out any librarian cookie already on the browser, so the next person does not keep the menu. While a librarian is using the admin pages, the admin cookie still slides for 8 hours. Those pages do not run the kiosk idle timer.
- The admin cookie is HTTP-only, named `DIYLibrary.Admin`, and slides for 8 hours. The kiosk session cookie is separate (`DIYLibrary.Kiosk`) and expires after the idle timeout.
- Login throttling is in memory, per client address. On the kiosk, an unrecognized membership card counts as a failure. The fifth failure locks further card scans for 30 seconds, and each later failure doubles that wait up to 15 minutes. A successful librarian scan clears the count. A normal member card does not count as a failure and does not clear the count. A process restart clears it, which is acceptable on a single Pi. The kiosk is one client address, so a lockout also pauses every card checkout on that machine until the wait ends.
- `LanOnlyAdminMiddleware` allows loopback, RFC1918, link-local, and IPv6 unique-local addresses. Other addresses get 403 before the sign-in page. In Production a missing client address is also denied. Development and the in-process test host still allow a missing address, because `TestServer` does not set one.
- Book, member, and open-loan JSON lookups require the admin cookie. An anonymous request is sent to the kiosk scan field. `POST /Loans/Toggle` no longer exists. Those `/api` routes are included in the LAN check with the other librarian pages.
- Responses set `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Content-Security-Policy: frame-ancestors 'none'`, and `Referrer-Policy: no-referrer`.
- Kiosk logout, including the idle timeout, is a POST with the antiforgery token.
- Audit events store an action and a short detail string. They are for the librarian overview, not a surveillance log. The optional camera is out of scope.
- Saved cover URLs must be https and the host must be on `Library:Covers:AllowedHosts` (default `covers.openlibrary.org`). Downloads resolve the host and refuse private, loopback, and link-local addresses, and they do not follow redirects. A non-URL cover value is read only from the cover cache directory.
- SMTP passwords and librarian card numbers are not written to logs.
- The database file should be readable by the `diylibrary` user and not served as a static file. It lives under `data/`, which is gitignored.

The kiosk itself is a shared screen. The previous member's loans disappear on logout, and the idle page does not list other people's names.

## Error handling and UX principles

The interaction follows Don Norman's *The Design of Everyday Things*: people make slips, so the system should show its state, offer a way back, and avoid secret modes.

- **Feedback.** Every scan ends in a banner. Success and failure use text, a border, and a different tone (high for success, low for an error). Color is not the only signal: overdue loans say "Overdue".
- **Signifiers.** The scan field is labeled for a book, a card, or a return. The same field says that a librarian card or assigned book opens librarian tools. When that scan succeeds, a menu named Librarian shows Overview, Books, Members, and Loans. Buttons say **Go**, **Undo**, and **Log out**. Targets are at least 64px, which is a finger on a 7" panel.
- **Mapping.** The physical order is the screen order: card first, then the book on the reader. The heading changes from "Scan your card" to "Hello, {name}" so the signed-in state is not a hidden mode.
- **Constraints.** The rule that a member card never shares a code with a book, the one-open-loan index, and the "checked out to another member" message stop states the catalog cannot represent. The librarian flag and the LAN check constrain librarian tools. The last librarian cannot be removed.
- **Undo.** One **Undo** reverses the last checkout or the last return. A second undo is not offered, which keeps the conceptual model to a single slip.
- **Error recovery.** Unknown cards, inactive cards, unknown tags, and books on loan to someone else each have their own sentence and a next step ("ask a librarian"). Librarians can still close a loan from the admin list when the tag fails.
- **No hidden modes.** There is no scan mode to toggle. The same field takes cards and tags, and that field is also how a librarian signs in. The menu appears only after a scan that belongs to a librarian. The page works, more slowly, with JavaScript disabled: autofocus plus Enter still posts the form. The idle timer needs JavaScript; the server session expires on its own if that script never runs.
- **Forcing functions.** A book scan does not borrow until a card scan checks the bag out. Only an active librarian's card, or the RFID tag of a book assigned to an active librarian, opens the librarian menu.

Unexpected exceptions in Production render a short kiosk error page with a request id and a way back to the idle screen. Development uses the developer exception page.

## Testing strategy

Tests are xUnit in `DIYLibrary.Tests`. They use real SQLite files in a temp directory, the embedded migration, and Dapper. They do not mock the database, because the partial unique index is the rule we care about.

- `LoanServiceTests` cover borrow and return, the 14 day due instant, ISBN lookup, two copies of one ISBN, a second member blocked from an open loan, inactive members, unknown tags, undo of checkout and return, a partial undo that is not reported as full success, librarian force-return, and a raw second insert that must hit SQLite constraint 19.
- `LanAccessTests` cover private versus public addresses, a middleware rejection of a public client, and a missing client address denied in Production.
- `KioskFlowTests` boots the app with `WebApplicationFactory`, seeds the development catalog, and drives the antiforgery form: card scan, borrow, return, unknown card, logout, the shelf list, librarian sign-in from a card or an assigned book, an ISBN that does not elevate, the last-librarian guard, lockout of card scans, and session revocation when the flag is removed.
- `CatalogAuthTests` check that anonymous catalog lookups are redirected to login and that `/Loans/Toggle` is gone.
- `LibrarianAccessTests` check that only active flagged members are librarians, that an assigned RFID signs that librarian in, that an ISBN and a non-librarian or inactive assignment do not, setting and clearing the flag, the `--add-librarian` command, and the growing lockout.
- `CoverImageServiceTests` check caching, refused hosts and private addresses, and cover reads that stay inside the cache directory.

`dotnet test DIYLibrary.slnx` is the check that CI runs on every push and pull request (`.github/workflows/ci.yml`, .NET 10 SDK).

What is not covered yet: GPIO hardware, SMTP, the Open Library HTTP call, Chromium on a real panel, and the systemd unit. Those need a Pi or a fake device seam. GPIO reading, overdue email, and Open Library import are not implemented, so the unit tests do not call them.

## Roadmap

The README phases stay the product sequence. This scaffold lands the core of phases 1–3 and the scheduling shells of phase 4.

| Phase | README goal | In this scaffold |
| --- | --- | --- |
| 1 | Card scan, RFID scan, borrow and return, Dapper and SQLite | Done for keyboard-wedge tags and ISBNs, including the partial unique index. GPIO reading is not implemented |
| 2 | Touch kiosk UI and Chromium kiosk mode | Touch views, idle logout, and `deploy/` kiosk autostart are in place. Confirm on a real 7" panel |
| 3 | Admin area and Open Library import | Librarian sign-in from a card or assigned book, catalog, members, and loans are in place. Open Library import is not implemented |
| 4 | Overdue reminders, nightly backups, receipt printer, camera | Backup snapshot and the reminder schedule exist. Email, the printer, and the camera are not implemented |

## Open questions

- Should any signed-in member be able to return a book, or only the member who borrowed it? Today only the borrower can return it at the kiosk. Librarians can close any open loan.
- A card or an assigned book is still a weak credential. Should librarian scans be paired with a second factor such as a personal PIN? Today they are not. The tradeoff is recorded under Security and privacy.
- The Pi service is HTTP on loopback so the kiosk browser can reach it and the LAN cannot. TLS is not configured. If admin must be opened from another machine, terminate TLS first and only then bind a wider address.
- Should due dates be calendar days at local closing time instead of 14 × 24 hours from the scan?
- Should cover images be cached on disk so the confirmation still shows a cover when the building network is down?
- Which 13.56 MHz reader will the space actually buy? The software default is a USB keyboard wedge. RC522 and PN532 stay behind `Library:RfidMode` until one is on the bench.
- Is the backup target a folder, a USB stick, or a private git repo? The snapshot writer is done; the git push is not.
- Do we need `Lost` or `Damaged` as book statuses, and do we need renewals?
- What prefix or suffix is the shop scanner already programmed to send, and do we need to strip a check character?
- Are email and phone required for a member, or optional until reminders exist? They are optional today.
