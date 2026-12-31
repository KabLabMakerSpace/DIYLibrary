# DIYLibrary

A self-service book lending kiosk for the KabLab MakerSpace, built on a Raspberry Pi 5 with a touchscreen. Members scan their barcode membership card and the barcode on a book, then tap to borrow or return — no staff needed.

The design is written up in [docs/DESIGN.md](docs/DESIGN.md). Hooking up the Mini E2100 scanner's 12-pin FPC cable is in [docs/E2100-FPC.md](docs/E2100-FPC.md). Wiring a beep to pin 9 of that cable is in [docs/E2100-BEEP-CIRCUIT.md](docs/E2100-BEEP-CIRCUIT.md). Switching pin 12 so a Raspberry Pi can enable and disable capture is in [docs/E2100-TRIGGER-CIRCUIT.md](docs/E2100-TRIGGER-CIRCUIT.md). ArduShop's product details for that module are in [docs/E2100-ARDUSHOP-REFERENCE.md](docs/E2100-ARDUSHOP-REFERENCE.md). The engine manual, including the USB and TTL-UART setup barcodes, is [docs/E2100-USER-MANUAL-V1.1.1.pdf](docs/E2100-USER-MANUAL-V1.1.1.pdf). A DIN rail box that stands tall on the rail, 26 mm wide inside, with slide-in shelf carriers for the power regulator and the passive buzzer module, is in [docs/din-rail-carrier-box](docs/din-rail-carrier-box/README.md).

## Features

- **Self-service checkout and return** on a touch-friendly kiosk screen
- **Barcode membership cards** (Code 128 or QR) read by a USB barcode scanner
- **Barcode books** (ISBN barcode labels) read by that same USB barcode scanner
- **Automatic book import** from an ISBN scan using the Open Library API (title, author, cover)
- **Librarian area** for managing books, members, loans, and overdue reports. A librarian opens it by scanning their membership card at the kiosk scan field. A member is a librarian when `IsLibrarian` is set on their row. A book barcode, or a card that is not a librarian, does not open it. The **Reboot** menu restarts the Pi after a confirm step
- **Overdue reminders** by email on a nightly schedule
- **Offline-first**: runs entirely on the Pi with a local SQLite database
- **Nightly backups** of the database

## Hardware

| Part | Notes |
|---|---|
| Raspberry Pi 5 (4 GB or more) | 64-bit Raspberry Pi OS |
| Raspberry Pi Touch Display 2 (7") | Plus a case or kiosk stand |
| USB barcode scanner (1D/2D) | Keyboard-emulation (HID) mode; reads member cards and book ISBNs. Mini E2100 12-pin FPC hookup: [docs/E2100-FPC.md](docs/E2100-FPC.md). Beep circuit: [docs/E2100-BEEP-CIRCUIT.md](docs/E2100-BEEP-CIRCUIT.md). Trigger circuit: [docs/E2100-TRIGGER-CIRCUIT.md](docs/E2100-TRIGGER-CIRCUIT.md). ArduShop product details: [docs/E2100-ARDUSHOP-REFERENCE.md](docs/E2100-ARDUSHOP-REFERENCE.md). User manual: [docs/E2100-USER-MANUAL-V1.1.1.pdf](docs/E2100-USER-MANUAL-V1.1.1.pdf) |
| HF RFID reader, 13.56 MHz | Preferred: USB keyboard-emulation reader. Alternative: RC522 or PN532 on SPI/I²C |
| RFID book tags | ISO 15693 (ICODE SLIX) or NTAG213 stickers, placed inside the back cover |
| USB barcode scanner (1D/2D) | Keyboard-emulation (HID) mode; reads member cards and book barcodes |
| microSD 64 GB+ or NVMe drive | NVMe recommended for durability |
| Optional: thermal receipt printer | Due-date slips |
| Optional: Pi Camera Module 3 | Snapshot at checkout |

## Software stack

- **.NET 10** and **ASP.NET Core MVC** with Razor views
- **Dapper** with **Microsoft.Data.Sqlite** for lightweight, explicit SQL
- **SQL migration scripts** (plain `.sql` files applied in order at startup, e.g. with DbUp)
- **Chromium** in kiosk mode as the front end
- **systemd** to run the app as a service on boot

## Architecture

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
    System_Ext(backup, "Backup Target", "USB drive or GitHub repository")

    Rel(member, kiosk, "Scans card and book barcodes", "Touch")
    Rel(admin, web, "Manages library", "HTTPS over LAN")
    Rel(barcode, kiosk, "Card and book barcode scans", "USB HID")
    Rel(kiosk, web, "Posts scans, renders views", "HTTP")
    Rel(web, db, "Reads and writes", "Dapper/SQL")
    Rel(worker, db, "Reads loans, writes backups", "Dapper/SQL")
    Rel(web, openlib, "Looks up ISBNs", "HTTPS/JSON")
    Rel(worker, smtp, "Sends reminders", "SMTP")
    Rel(worker, backup, "Copies database nightly", "File copy / git push")
```

## Kiosk flow

1. The home screen shows the catalog covers and a **Start** button, in the same spirit as the vending machine's "Touch To Shop" screen.
2. **Start** opens the book bag. Each scanned book is added, and a book can be removed before checkout.
3. The member **scans their card** to borrow every book in the bag (default due date 14 days). An empty bag plus a card shows that member's current loans.
4. Scanning a book that is already on loan to the signed-in member **returns** it.
5. A confirmation screen shows the titles and due date. The session, including the bag, **logs out automatically** after 30 seconds of inactivity and returns to the home screen.

## Data model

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

A book has at most one open loan (`ReturnedAt IS NULL`), enforced with a partial unique index on `Loans(BookId) WHERE ReturnedAt IS NULL`. Dates are stored as ISO 8601 text.

## Planned project layout

```
DIYLibrary.Web/
  Areas/Admin/            Admin controllers and views
  Controllers/            KioskController, BooksController, MembersController, LoansController
  Data/                   DbConnectionFactory, repositories (Dapper), Migrations/*.sql
  Models/                 Member, Book, Loan, Event, view models
  Services/               LoanService, OpenLibraryClient, ReminderService, BackupService
  Views/Kiosk/            Touch-optimized kiosk views
  wwwroot/js/scan.js      Captures barcode-scanner keyboard input
DIYLibrary.Tests/
deploy/                   systemd unit, kiosk launcher, setup script
deploy/pi/                boot scripts that pull, publish, and start the kiosk
```

## Getting started

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet restore DIYLibrary.slnx
dotnet test DIYLibrary.slnx
dotnet run --project DIYLibrary.Web
```

`dotnet run` applies the SQL migrations on startup. Open http://localhost:5000. In Development the database is `DIYLibrary.Web/data/library.db`, and the app seeds two members and a shelf of sample books (maker, electronics, Raspberry Pi, woodworking, 3D printing, and a few general and children's titles). A database that already has some of those ISBNs only gains the missing ones. Grace Hopper (`M-1002`) is the sample librarian. At the kiosk scan field, scan `M-1002` and the librarian menu appears. There is no separate sign-in step. A book barcode does not sign a librarian in.

| Card | Member |
| --- | --- |
| M-1001 | Ada Lovelace |
| M-1002 | Grace Hopper (librarian) |

| Barcode | Book |
| --- | --- |
| `9780465050659` | The Design of Everyday Things |
| `9780135957059` | The Pragmatic Programmer |
| `9781680450262` | Make: Electronics |

Scan one or more book barcodes into the book bag, then scan a membership card to borrow them. With an empty bag, a card shows that member's loans, and scanning a book they already have returns it. The session, including the bag and the librarian menu, logs out after 30 seconds without input. A librarian card at that same scan field opens the librarian menu. Librarian tools are also at http://localhost:5000/Dashboard, which sends you back to the scan field until a librarian badge scan succeeds.

On the Raspberry Pi, the boot setup in [deploy/pi/README.md](deploy/pi/README.md) pulls a configured branch, publishes when that commit changed, and opens Chromium. The database and production settings stay outside the git checkout.

To copy a build from another machine instead, publish a self-contained `linux-arm64` folder:

```bash
dotnet publish DIYLibrary.Web -c Release -r linux-arm64 --self-contained true -o publish
```

Copy `publish/` and `deploy/` to the Pi, then:

```bash
sudo ./deploy/setup.sh /path/to/publish
```

That installs `deploy/diylibrary.service` and a Chromium autostart entry that opens `http://127.0.0.1:5000` in kiosk mode. The browser is launched with `--touch-events=enabled` so a finger swipe can move the cover row. The service listens on `127.0.0.1` only, so the kiosk and the librarian sign-in page stay on the Pi and are not sent in the clear across the LAN. The kiosk footer shows a QR code for this repository. It is drawn in the app from `RepoQr.Url`; change that string and restart to regenerate it. Overdue email and Open Library import are not implemented. Details are in [docs/DESIGN.md](docs/DESIGN.md).

Librarians can mark other members as librarians from **Members**. To add the first librarian on a new install, run this once on the Pi (it creates the member if the card is new, or flags an existing member):

```bash
cd /opt/diylibrary
sudo -u diylibrary ASPNETCORE_ENVIRONMENT=Production ./DIYLibrary.Web --add-librarian 0001 "Full Name"
```

On a Pi installed with `deploy/pi`, run that from `/opt/diylibrary/current` instead. The steps are in [deploy/pi/README.md](deploy/pi/README.md).

The app will not let you remove the librarian flag from, or deactivate, the last active librarian.

## Roadmap

- [ ] Phase 1: Member barcode scan, book barcode scan, borrow and return with Dapper and SQLite
- [ ] Phase 2: Touch kiosk UI and Chromium kiosk mode
- [ ] Phase 3: Admin area and Open Library import
- [ ] Phase 4: Overdue reminders, nightly backups, receipt printer, camera

## Design principles

The kiosk follows ideas from Don Norman's *The Design of Everyday Things*: clear feedback for every scan (sound, LED, on-screen confirmation), easy undo for a mistaken checkout or return, no hidden modes, and big, obvious touch targets.

## License

TBD
