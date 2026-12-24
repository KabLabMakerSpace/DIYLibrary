# DIYLibrary design

DIYLibrary is the self-service lending kiosk for the KabLab MakerSpace. A member scans a barcode membership card and the barcode on a book, and the kiosk borrows or returns that copy. The machine is a Raspberry Pi 5 with a 7" touchscreen, running the ASP.NET Core app under systemd and Chromium in kiosk mode.

This document is the design behind the scaffold in this repository. The [README](../README.md) is the product spec; where they disagree, the README's data model and kiosk flow win and this document should be updated to match.

## Goals

- A member can borrow and return a book at the kiosk with no staff present.
- The catalog, loans, and audit trail live in a SQLite file on the Pi, so the kiosk works when the building network is down.
- Librarians can manage members, books, and open loans on the kiosk. Scanning a librarian's membership card at the kiosk scan field signs them in and shows the librarian menu. A librarian is a member with `IsLibrarian` set. A book barcode does not. The Pi does not serve that area on the LAN.
- Every scan produces an obvious result: what happened, to which book, and what the member can do next.
- The same codebase runs on a developer laptop and on the Pi. The barcode scanner is a USB keyboard wedge, so typing a code into the scan field runs the same path.

## Non-goals

- A public internet catalog, user accounts, or a multi-branch library system.
- Entity Framework, a separate database server, or a client-side SPA.
- Guaranteed email delivery, a receipt printer, or a checkout camera. Overdue email and Open Library import are not implemented.
- RFID, NFC, or any other book tag. Books and membership cards are barcodes only.
- Serving the admin area on the public internet.

## Users and use cases

| User | What they are trying to do | How the kiosk responds |
| --- | --- | --- |
| Member | Check out a book on the way to a bench | Scan their badge, then the book barcode. The screen shows the title and the due date. |
| Member | Return a book they already have | Scan the card, then the same barcode. The loan closes and the screen says it was returned. |
| Member | Borrow several books in one visit | Stay signed in and scan each barcode. Each scan is its own borrow or return. |
| Member | Undo a scan they did not mean | Tap **Undo** once. That reverses only the last checkout or return. |
| Member | Walk away | After 30 seconds with no touch or scan, the session ends and the idle screen returns. |
| Librarian | Add a member or a copy | Scan their own card at the kiosk. The librarian menu appears. |
| Librarian | See what is overdue, or close a loan when a barcode will not read | The loans page lists open loans and can mark one returned. |
| Operator | Keep a copy of the database and remind people about overdue books | Nightly hosted services snapshot SQLite and count overdue loans. |

A membership badge barcode can be any code; the old `M-` prefix is optional. The kiosk tells a badge from a book without a mode switch by looking the scan up as a member first and then as a book. A code that starts with `M-` is always treated as a badge. Book barcodes are ISBNs, with or without hyphens, read by the same scanner. Because members are checked first, the app refuses a member badge that matches a book's ISBN, and a book ISBN that matches a member badge.

## Hardware

The kiosk is a single appliance. Preferred input devices all pretend to be a USB keyboard, so a developer laptop can run the same flow by typing into the scan field.

| Part | Role | Notes |
| --- | --- | --- |
| Raspberry Pi 5, 4 GB or more | Host | 64-bit Raspberry Pi OS, linux-arm64 |
| Raspberry Pi Touch Display 2, 7" | Kiosk screen | 720×1280 native; the UI is aimed at landscape 1280×720 and still usable at 800×480 |
| Case or kiosk stand | Holds the display at the bench | Nothing in software assumes a particular stand |
| USB barcode scanner, keyboard emulation | Member cards and ISBNs | Code 128 or QR. Program it with an Enter suffix and no prefix. Mini E2100 cable hookup: [E2100-FPC.md](E2100-FPC.md). Beep on pin 9: [E2100-BEEP-CIRCUIT.md](E2100-BEEP-CIRCUIT.md). Trigger on pin 12: [E2100-TRIGGER-CIRCUIT.md](E2100-TRIGGER-CIRCUIT.md) |
| HF RFID reader, 13.56 MHz | Book tags | Preferred: USB keyboard-emulation reader. Alternate: RC522 or PN532 on SPI or I²C |
| RFID stickers | One tag per copy | ISO 15693 (ICODE SLIX) or NTAG213, inside the back cover |
| USB barcode scanner, keyboard emulation | Member cards and book barcodes | Code 128 or QR. Program it with an Enter suffix and no prefix |
| microSD 64 GB+ or NVMe | OS and the SQLite file | NVMe is preferred; the database is a small file either way |
| Optional thermal printer | Due-date slips | Not driven by this scaffold |
| Optional Camera Module 3 | Checkout snapshot | Not driven by this scaffold |

The scanner types into the kiosk scan field and ends with Enter. A missing scanner does not stop the app: the same field accepts a typed barcode.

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

    Rel(member, kiosk, "Scans a card and book barcodes")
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
        Container(worker, "Background Services", ".NET 10 hosted services", "Overdue reminders and nightly backups")
        ContainerDb(db, "Library Database", "SQLite via Dapper", "Members, books, loans, and audit events")
    }

    System_Ext(barcode, "USB Barcode Scanner", "Reads membership cards and book barcodes as keyboard input")
    System_Ext(openlib, "Open Library API", "Book metadata and cover images")
    System_Ext(smtp, "Email Service", "SMTP for overdue reminders")
    System_Ext(backup, "Backup Target", "USB drive or a local folder")

    Rel(member, kiosk, "Scans card and book barcodes", "Touch")
    Rel(admin, web, "Manages library", "HTTP over LAN")
    Rel(barcode, kiosk, "Card and book barcode scans", "USB HID")
    Rel(kiosk, web, "Posts scans, renders views", "HTTP")
    Rel(web, db, "Reads and writes", "Dapper/SQL")
    Rel(worker, db, "Reads loans, writes backups", "Dapper/SQL")
    Rel(web, openlib, "Looks up ISBNs", "HTTPS/JSON")
    Rel(worker, smtp, "Sends reminders", "SMTP")
    Rel(worker, backup, "Copies database nightly", "SQLite backup API")
```

### Request path

```mermaid
flowchart LR
    wedge["USB barcode scanner"] --> page["scan.js"]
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
| `wwwroot/js/scan.js` | Captures barcode-scanner bursts that end in Enter, posts them, resets the idle timer, plays a short tone, and drags the home cover row |
| `BooksController`, `MembersController`, `LoansController` | Librarian-only JSON lookups. They require the admin cookie. The old unauthenticated loan toggle is gone; the kiosk posts scans to `/Kiosk/Scan` |
| Librarian menu | Shown on the kiosk after a librarian card scan. Links to the catalog, members, loans, and overview. There is no separate sign-in screen in the normal flow |
| `LoanService` | Borrow/return toggle, copy choice when an ISBN matches several books, undo, librarian force-return |
| `Data/*Repository` | Explicit SQL with Dapper. Checkout, return, and undo run in one SQLite transaction with the matching audit event |
| `MigrationRunner` | Applies embedded `Data/Migrations/*.sql` in name order and records them in `SchemaVersions` |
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

- `Members.BadgeBarcode` is unique. The app stores it uppercased, so `m-1001` and `M-1001` are the same badge. It can be any code of up to 64 characters without spaces; `M-` is not required.
- `Books.Isbn` is the barcode the kiosk matches. Hyphens and spaces are ignored when the digits are an ISBN-10 or ISBN-13. Several copies may share one ISBN. A blank ISBN is stored as NULL, and that copy cannot be scanned until a barcode is recorded.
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

Migration `003_LibrarianBooks.sql` added `Books.LibrarianMemberId` so a unique RFID tag on a copy could sign that librarian in. Migration `005_DropRfid.sql` removes that column and `Books.RfidTagId`. A book barcode is not a librarian credential: an ISBN is printed on the book and can match several copies. An open loan does not make a book a credential either. Librarians sign in by scanning their membership badge.

## Kiosk UX flow

1. The checkout screen says **Scan a book** and shows one scan field. It tells librarians to scan their card. There is no separate librarian sign-in page in this flow.
2. A badge scan (a code that belongs to a member, or any code that starts with `M-`) loads the member's name and open loans. If that member is an active librarian, the same scan also opens the librarian menu. An unknown or inactive card stays on the screen with a reason and does not open the menu. A card that belongs to a member who is not a librarian does the usual checkout and does not open the menu.
3. A book scan toggles that copy. On loan to this member means return. Available means borrow, due `LoanDays` from now. On loan to someone else is an error, not a transfer.
4. The confirmation names the book, shows the cover when the URL is https on an allowed host, and offers **Undo**.
5. With no pointer, key, or scan for `KioskTimeoutSeconds` (default 30), the page posts logout with the antiforgery token. The server session uses the same idle timeout. Activity also posts a heartbeat so the session does not expire while someone is only touching the screen.

A book scan before a card scan does not borrow anything. It goes into the book bag. A book barcode never signs a librarian in.

### Librarian sign-in from the scan field

```mermaid
sequenceDiagram
    actor Librarian
    participant Scanner as USB scanner
    participant Page as Kiosk page
    participant Kiosk as KioskController
    participant DB as SQLite

    Librarian->>Scanner: Scan membership badge
    Scanner->>Page: Keys then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>DB: Find member by badge
    DB-->>Kiosk: Active member with IsLibrarian
    Kiosk->>Kiosk: Set admin cookie and kiosk session
    Kiosk-->>Page: Librarian menu plus the kiosk
```

A card for anyone else, an unknown card, or a book barcode skips that cookie. The kiosk then does the usual member or bag behavior.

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
    Member->>Scanner: Scan the book barcode
    Scanner->>Page: ISBN then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>Loans: Toggle(member, barcode)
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
    Member->>Scanner: Scan the same book barcode
    Scanner->>Page: ISBN then Enter
    Page->>Kiosk: POST /Kiosk/Scan
    Kiosk->>Loans: Toggle(member, barcode)
    Loans->>DB: Open loan belongs to this member
    Loans->>DB: Set ReturnedAt, mark book Available, write Return
    Kiosk-->>Page: Returned. Thank you. Undo is available
```

When an ISBN matches more than one copy, the toggle prefers the copy this member already has out (so the scan returns their copy) and otherwise the available copy with the lowest copy number. If every copy is out to other people, the scan is rejected.

The same barcode posted again within 400ms is ignored. That absorbs the extra Enter some wedges emit, without turning one scan into a borrow immediately followed by a return.

## Barcode scanner input

`wwwroot/js/scan.js` is the wedge listener. The USB barcode scanner is the only reader. It acts as a keyboard.

- The scan field is real and focused. A person can type a code and press **Go**. The form posts without JavaScript, so a broken script does not trap the kiosk. JavaScript adds the idle timer, the tone, and refocus after a tap.
- Keys that land outside the field are buffered. If they arrive faster than 50ms apart and end in Enter, the script puts that buffer in the field and submits it. That is the keyboard-wedge path when focus has slipped.
- Scanners should be programmed with an Enter suffix and no prefix. The kiosk trims the code and uppercases it.

Badge versus book is a lookup, not a hidden mode. `M-` followed by more characters is always a membership badge. Any other code is a badge when it is a member's barcode, and otherwise a book barcode. A code that matches no member and no book counts toward the same lockout as an unknown `M-` badge. ISBNs may contain hyphens; lookup compares the digits when there are 10 or 13 of them. When one ISBN matches several copies, the kiosk returns the copy this member already has out, or otherwise adds the available copy with the lowest copy number.

## Admin features

`/Admin` is cookie-authenticated.

- Sign-in is a scan at the kiosk, not a separate form. It succeeds for an active member with `IsLibrarian` set. A book barcode does not sign anyone in. Failures are logged without the card number. After 5 unrecognized membership cards from the same client address, card scans are locked, and each further failure doubles the wait, from 30 seconds up to 15 minutes. Book scans keep working during that wait. A successful librarian scan clears the count. `POST /Account/Login` still accepts a librarian card and uses the same lockout, for a posted card; the kiosk does not send people there first.
- The admin cookie carries the member id. Every request rechecks that the member is still active and still a librarian, so removing the flag or deactivating the member ends their session.
- The overview counts members, books, open loans, and overdue loans, and lists recent audit events.
- Librarians can add a book (title, author, ISBN, copy number, cover URL) and add a member, optionally as a librarian. Member badge barcodes can be any code without spaces; `M-` is optional. Librarians can also edit a member's name, badge barcode, email, phone and librarian flag from the Members list. The badge must stay unique and must not match a book's ISBN, and the only active librarian cannot be demoted.
- Librarians can deactivate or reactivate a member, and make a member a librarian or remove the flag. Deactivate is the way to retire a card; rows are not deleted, so loan history stays intact. The last active librarian cannot be deactivated or lose the flag.
- The loans page lists every open loan and can mark one returned when a barcode will not scan.
- A signed-in librarian sees **Reboot** in the menu. It opens a confirm page. **Restart the Pi** posts to `/Dashboard/Reboot` and asks systemd to reboot. Cancel goes back to the overview. The menu item is hidden until a librarian is signed in.
- ISBN lookup on the add-book form calls `OpenLibraryClient`. Today that client is a stub and the page says to type the title by hand.

In Development the seeder makes Grace Hopper (`M-1002`) a librarian and fills the shelf with sample books. Covers are `https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg`. A later startup inserts only ISBNs that are not already stored, matched on digits, so the original rows stay put. On a new install, add the first librarian from the command line (see Configuration).

## Background jobs

Both are `BackgroundService` implementations. They sleep until the next configured local hour (default 02:00) and then run. A crash in one run is logged; the process stays up.

| Service | What it does now | Not implemented |
| --- | --- | --- |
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
| `Library:Smtp:*` | empty host, port 587 | Reminder mail settings. Email is not implemented |
| `Library:Covers:AllowedHosts` | `covers.openlibrary.org` | Hosts allowed for saved cover URLs and the first download request |
| `Library:Backup:TargetDirectory` | `data/backups` | Snapshot folder |
| `Library:Backup:HourLocal` | `2` | Local hour for the snapshot |
| `Library:Reminder:HourLocal` | `2` | Local hour for the overdue pass |
| `Library:Admin:LanOnly` | `true` | Reject public client addresses on `/Admin` |

Add or promote a librarian from the command line. It applies migrations, flags the member (and reactivates them), or creates the member when the card is new and a name is given, then exits:

```bash
dotnet run --project DIYLibrary.Web -- --add-librarian 0001 "Full Name"
```

On the Pi, run it as the service user from the install folder: `cd /opt/diylibrary && sudo -u diylibrary ASPNETCORE_ENVIRONMENT=Production ./DIYLibrary.Web --add-librarian 0001 "Full Name"`. Old `Library:Admin:Pin` and `PinHash` settings are ignored and can be deleted. Do not commit `appsettings.Production.json`.

Startup validates the options and will not serve traffic with a non-positive loan length. Old `Library:RfidMode` settings are ignored and can be deleted.

## Deployment on the Pi

The kiosk runs on the Pi. Both install paths share `deploy/kiosk-browser.sh`, `deploy/diylibrary-reboot.rules`, and `deploy/appsettings.Production.example.json`.

**Boot from GitHub** is the lab machine. `deploy/pi/install.sh` runs once. On every boot, `diylibrary-update.service` fetches the branch named by `DIYLIBRARY_BRANCH` in `/etc/diylibrary/diylibrary.env`, using a read-only deploy key. It publishes `DIYLibrary.Web` for `linux-arm64` in Release only when that commit is not already built. The test project is not part of that publish. The app service runs `/opt/diylibrary/current`. SQL migrations run inside the app at startup, the same way they do for `dotnet run`. The database and `appsettings.Production.json` live under `/opt/diylibrary/state`, outside the git checkout in `/opt/diylibrary/src`. A pull cannot replace them. If the network, the fetch, or the publish fails, the service keeps the last good release. `diylibrary-kiosk.service` waits until `http://127.0.0.1:5000/health` answers, then opens Chromium. Steps, logs, and how to leave kiosk mode are in [deploy/pi/README.md](../deploy/pi/README.md).

**Copy a publish from another machine** when the Pi should not build it:

1. On a build machine with the .NET 10 SDK:

```bash
dotnet publish DIYLibrary.Web -c Release -r linux-arm64 --self-contained true -o publish
```

2. Copy `publish/` and `deploy/` to the Pi.
3. Create `appsettings.Production.json` next to the binary from `deploy/appsettings.Production.example.json`.
4. `sudo ./deploy/setup.sh /path/to/publish`

`setup.sh` creates a system user `diylibrary`, installs `rsync` when `apt-get` is available, and copies the publish to `/opt/diylibrary` with `rsync --exclude data --exclude appsettings.Production.json`. It also installs `deploy/diylibrary-reboot.rules` into `/etc/polkit-1/rules.d/` so the librarian **Reboot** menu can restart the Pi. An existing install needs that script run again before the new menu item works. If `rsync` is missing, the script stops instead of copying over the database or the production settings. It installs `deploy/diylibrary.service` and enables it. It also drops `deploy/diylibrary-kiosk.desktop` into the desktop user's autostart. That entry runs `deploy/kiosk-browser.sh`, which waits until `http://127.0.0.1:5000/health` answers and launches `chromium` or `chromium-browser` in kiosk mode. The browser is started with `--incognito` so a password-save bubble cannot cover the librarian sign-in page, and with `--touch-events=enabled` so the official touchscreen reports touches. Without that flag, Chromium on Raspberry Pi OS often turns a finger into mouse clicks, and a swipe cannot drag the cover row.

The service listens on `http://127.0.0.1:5000` only. Chromium on the same Pi still opens the kiosk and the librarian sign-in page. Other machines on the LAN cannot reach admin, so librarian card numbers are not sent in the clear across the network. TLS is not configured, and the app does not redirect to HTTPS or send HSTS. `LanOnlyAdminMiddleware` remains as a second check if the bind address is ever widened: public addresses are rejected, and in Production a missing client address is rejected too.

`/health` returns `ok` for the browser wait loop and for a future watchdog.

## Security and privacy

- A librarian card is a bearer credential: anyone holding a copy of the barcode can open the librarian area at the kiosk. That trades the shared PIN's secrecy for per-person accountability (each sign-in is logged against the member) and easy revocation (clear the flag). Keep librarian cards out of photos. Replace a lost card by deactivating it. A book barcode is not a credential, because an ISBN is printed on the book and can match every copy. A book that is only on loan to a librarian is not a credential either.
- Kiosk logout, including the 30 second idle timeout, also signs out the librarian cookie. A membership card that is not an active librarian signs out any librarian cookie already on the browser, so the next person does not keep the menu. While a librarian is using the admin pages, the admin cookie still slides for 8 hours. Those pages do not run the kiosk idle timer.
- The admin cookie is HTTP-only, named `DIYLibrary.Admin`, and slides for 8 hours. The kiosk session cookie is separate (`DIYLibrary.Kiosk`) and expires after the idle timeout.
- Login throttling is in memory, per client address. On the kiosk, an unrecognized membership card counts as a failure. The fifth failure locks further card scans for 30 seconds, and each later failure doubles that wait up to 15 minutes. A successful librarian scan clears the count. A normal member card does not count as a failure and does not clear the count. A process restart clears it, which is acceptable on a single Pi. The kiosk is one client address, so a lockout also pauses every card checkout on that machine until the wait ends.
- `LanOnlyAdminMiddleware` allows loopback, RFC1918, link-local, and IPv6 unique-local addresses. Other addresses get 403 before the sign-in page. In Production a missing client address is also denied. Development and the in-process test host still allow a missing address, because `TestServer` does not set one.
- Book, member, and open-loan JSON lookups require the admin cookie. An anonymous request is sent to the kiosk scan field. `POST /Loans/Toggle` no longer exists. Those `/api` routes are included in the LAN check with the other librarian pages.
- Responses set `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Content-Security-Policy: frame-ancestors 'none'`, and `Referrer-Policy: no-referrer`.
- Kiosk logout, including the idle timeout, is a POST with the antiforgery token.
- Audit events store an action and a short detail string. They are for the librarian overview, not a surveillance log. The optional camera is out of scope.
- Saved cover URLs must be https and the host must be on `Library:Covers:AllowedHosts` (default `covers.openlibrary.org`). Downloads resolve the host and refuse private, loopback, and link-local addresses. The HTTP client does not follow redirects on its own. A cover response may redirect at most three times, and only to another allowed host or to `archive.org` and its subdomains, which is where Open Library stores the image. Each hop is checked the same way. A non-URL cover value is read only from the cover cache directory.
- SMTP passwords and librarian card numbers are not written to logs.
- Reboot is a librarian POST with the antiforgery token. The app runs `systemctl reboot --ignore-inhibitors`. It does not call sudo. The service keeps `NoNewPrivileges=true`. polkit allows only the `diylibrary` user, and only the reboot actions. A machine that is not Linux reports that reboot works only on the Pi and does not start a process.
- The database file should be readable by the `diylibrary` user and not served as a static file. It lives under `data/`, which is gitignored.

The kiosk itself is a shared screen. The previous member's loans disappear on logout, and the idle page does not list other people's names.

## Error handling and UX principles

The interaction follows Don Norman's *The Design of Everyday Things*: people make slips, so the system should show its state, offer a way back, and avoid secret modes.

- **Feedback.** Every scan ends in a banner. Success and failure use text, a border, and a different tone (high for success, low for an error). Color is not the only signal: overdue loans say "Overdue".
- **Signifiers.** The scan field is labeled for a book, a card, or a return. The same field says that a librarian card opens librarian tools. When that scan succeeds, a menu named Librarian shows Overview, Books, Members, and Loans. Buttons say **Go**, **Undo**, and **Log out**. Targets are at least 64px, which is a finger on a 7" panel.
- **Mapping.** The physical order is the screen order: scan the book barcodes, then the membership card. The heading changes from "Scan a book" to "Hello, {name}" so the signed-in state is not a hidden mode.
- **Constraints.** The rule that a member badge never shares a code with a book, the one-open-loan index, and the "checked out to another member" message stop states the catalog cannot represent. The librarian flag and the LAN check constrain librarian tools. The last librarian cannot be removed.
- **Undo.** One **Undo** reverses the last checkout or the last return. A second undo is not offered, which keeps the conceptual model to a single slip.
- **Error recovery.** Unknown cards, inactive cards, unknown barcodes, and books on loan to someone else each have their own sentence and a next step ("ask a librarian"). Librarians can still close a loan from the admin list when the barcode fails.
- **No hidden modes.** There is no scan mode to toggle. The same field takes cards and book barcodes, and that field is also how a librarian signs in. The menu appears only after a membership badge that belongs to a librarian. The page works, more slowly, with JavaScript disabled: autofocus plus Enter still posts the form. The idle timer needs JavaScript; the server session expires on its own if that script never runs.
- **Forcing functions.** A book scan does not borrow until a card scan checks the bag out. Only an active librarian's membership badge opens the librarian menu.

Unexpected exceptions in Production render a short kiosk error page with a request id and a way back to the idle screen. Development uses the developer exception page.

## Testing strategy

Tests are xUnit in `DIYLibrary.Tests`. They use real SQLite files in a temp directory, the embedded migration, and Dapper. They do not mock the database, because the partial unique index is the rule we care about.

- `LoanServiceTests` cover borrow and return, the 14 day due instant, ISBN lookup, two copies of one ISBN, a second member blocked from an open loan, inactive members, unknown barcodes, undo of checkout and return, a partial undo that is not reported as full success, librarian force-return, and a raw second insert that must hit SQLite constraint 19.
- `LanAccessTests` cover private versus public addresses, a middleware rejection of a public client, and a missing client address denied in Production.
- `KioskFlowTests` boots the app with `WebApplicationFactory`, seeds the development catalog, and drives the antiforgery form: card scan, borrow, return, unknown card, logout, the shelf list, librarian sign-in from a membership badge, a book barcode that does not elevate, the last-librarian guard, lockout of card scans, and session revocation when the flag is removed.
- `CatalogAuthTests` check that anonymous catalog lookups are redirected to login and that `/Loans/Toggle` is gone.
- `LibrarianAccessTests` check that only active flagged members are librarians, that a book barcode does not sign a librarian in, setting and clearing the flag, the `--add-librarian` command, and the growing lockout.
- `MigrationTests` check that an existing database keeps its books and open loans when `005_DropRfid.sql` drops the RFID columns.
- `CoverImageServiceTests` check caching, refused hosts and private addresses, Open Library cover redirects, and cover reads that stay inside the cache directory.
- `HostRebootTests` check that a reboot request is `systemctl reboot --ignore-inhibitors`, that a non-Linux host does not start a process, that an anonymous request is sent to the kiosk, and that a signed-in librarian can confirm a reboot without the test host actually restarting.

`dotnet test DIYLibrary.slnx` is the check that CI runs on every push and pull request (`.github/workflows/ci.yml`, .NET 10 SDK).

What is not covered yet: SMTP, the Open Library HTTP call, Chromium on a real panel, and the systemd unit. Those need a Pi or a fake device seam. Overdue email and Open Library import are not implemented, so the unit tests do not call them.

## Roadmap

The README phases stay the product sequence. This scaffold lands the core of phases 1–3 and the scheduling shells of phase 4.

| Phase | README goal | In this scaffold |
| --- | --- | --- |
| 1 | Card scan, book barcode scan, borrow and return, Dapper and SQLite | Done for the USB barcode scanner, including the partial unique index |
| 2 | Touch kiosk UI and Chromium kiosk mode | Touch views, idle logout, and `deploy/` kiosk autostart are in place. Confirm on a real 7" panel |
| 3 | Admin area and Open Library import | Librarian sign-in from a membership badge, catalog, members, and loans are in place. Open Library import is not implemented |
| 4 | Overdue reminders, nightly backups, receipt printer, camera | Backup snapshot and the reminder schedule exist. Email, the printer, and the camera are not implemented |

## Open questions

- Should any signed-in member be able to return a book, or only the member who borrowed it? Today only the borrower can return it at the kiosk. Librarians can close any open loan.
- A membership badge is still a weak credential. Should librarian scans be paired with a second factor such as a personal PIN? Today they are not. The tradeoff is recorded under Security and privacy.
- The Pi service is HTTP on loopback so the kiosk browser can reach it and the LAN cannot. TLS is not configured. If admin must be opened from another machine, terminate TLS first and only then bind a wider address.
- Should due dates be calendar days at local closing time instead of 14 × 24 hours from the scan?
- Should cover images be cached on disk so the confirmation still shows a cover when the building network is down?
- Is the backup target a folder, a USB stick, or a private git repo? The snapshot writer is done; the git push is not.
- Do we need `Lost` or `Damaged` as book statuses, and do we need renewals?
- What prefix or suffix is the shop scanner already programmed to send, and do we need to strip a check character?
- Are email and phone required for a member, or optional until reminders exist? They are optional today.
