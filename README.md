# DIYLibrary

A self-service book lending kiosk for the KabLab MakerSpace, built on a Raspberry Pi 5 with a touchscreen. Members scan their barcode membership card, set an RFID-tagged book on the reader, and tap to borrow or return — no staff needed.

## Features

- **Self-service checkout and return** on a touch-friendly kiosk screen
- **Barcode membership cards** (Code 128 or QR) read by a USB barcode scanner
- **RFID-tagged books** (13.56 MHz HF stickers) read by a USB or GPIO RFID reader
- **Automatic book import** from an ISBN scan using the Open Library API (title, author, cover)
- **Admin area** (PIN-protected) for managing books, members, loans, and overdue reports, reachable from the kiosk or any device on the LAN
- **Overdue reminders** by email on a nightly schedule
- **Offline-first**: runs entirely on the Pi with a local SQLite database
- **Nightly backups** of the database

## Hardware

| Part | Notes |
|---|---|
| Raspberry Pi 5 (4 GB or more) | 64-bit Raspberry Pi OS |
| Raspberry Pi Touch Display 2 (7") | Plus a case or kiosk stand |
| USB barcode scanner (1D/2D) | Keyboard-emulation (HID) mode; reads member cards and book ISBNs |
| HF RFID reader, 13.56 MHz | Preferred: USB keyboard-emulation reader. Alternative: RC522 or PN532 on SPI/I²C |
| RFID book tags | ISO 15693 (ICODE SLIX) or NTAG213 stickers, placed inside the back cover |
| microSD 64 GB+ or NVMe drive | NVMe recommended for durability |
| Optional: thermal receipt printer | Due-date slips |
| Optional: Pi Camera Module 3 | Snapshot at checkout |

## Software stack

- **.NET 10** and **ASP.NET Core MVC** with Razor views
- **Entity Framework Core** with **SQLite**
- **SignalR** to push RFID reads to the kiosk page (when using a GPIO reader)
- **Iot.Device.Bindings** (`Mfrc522` / `Pn532`) for GPIO RFID readers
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
        Container(worker, "Background Services", ".NET 10 hosted services", "RFID reader polling, overdue reminders, nightly backups")
        ContainerDb(db, "Library Database", "SQLite via EF Core", "Members, books, loans, and audit events")
    }

    System_Ext(barcode, "USB Barcode Scanner", "Reads membership cards and ISBNs as keyboard input")
    System_Ext(rfid, "HF RFID Reader", "Reads book tags over USB HID or SPI/I2C")
    System_Ext(openlib, "Open Library API", "Book metadata and cover images")
    System_Ext(smtp, "Email Service", "SMTP for overdue reminders")
    System_Ext(backup, "Backup Target", "USB drive or GitHub repository")

    Rel(member, kiosk, "Scans card, taps books", "Touch")
    Rel(admin, web, "Manages library", "HTTPS over LAN")
    Rel(barcode, kiosk, "Card and ISBN scans", "USB HID")
    Rel(rfid, kiosk, "Tag IDs", "USB HID")
    Rel(rfid, worker, "Tag IDs", "SPI/I2C")
    Rel(kiosk, web, "Posts scans, renders views", "HTTP, SignalR")
    Rel(worker, web, "Pushes tag reads", "SignalR")
    Rel(web, db, "Reads and writes", "EF Core")
    Rel(worker, db, "Reads loans, writes backups", "EF Core")
    Rel(web, openlib, "Looks up ISBNs", "HTTPS/JSON")
    Rel(worker, smtp, "Sends reminders", "SMTP")
    Rel(worker, backup, "Copies database nightly", "File copy / git push")
```

## Kiosk flow

1. The idle screen asks the member to **scan their card**.
2. The kiosk shows the member's name and current loans with due dates.
3. The member **sets a book on the RFID reader**. If it's on loan to them, it's returned; otherwise it's borrowed with a due date (default 14 days).
4. A confirmation screen shows the cover and due date. The session **logs out automatically** after 30 seconds of inactivity.

## Data model

| Table | Key fields |
|---|---|
| `Members` | Id, Name, CardBarcode, PinHash, Email, Phone, IsActive |
| `Books` | Id, Isbn, Title, Author, CoverUrl, CopyNumber, RfidTagId, Status |
| `Loans` | Id, BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt |
| `Events` | Id, Timestamp, Type, MemberId, BookId, Details |

## Planned project layout

```
src/DIYLibrary.Web/
  Areas/Admin/            Admin controllers and views
  Controllers/            KioskController, BooksController, MembersController, LoansController
  Data/                   LibraryDbContext, migrations
  Models/                 Member, Book, Loan, Event, view models
  Services/               LoanService, OpenLibraryClient, ReminderService, RfidReaderService, BackupService
  Views/Kiosk/            Touch-optimized kiosk views
  wwwroot/js/scan.js      Captures scanner and RFID keyboard input
tests/DIYLibrary.Tests/
deploy/                   systemd unit, kiosk autostart, setup script
```

## Getting started (planned)

```bash
# Development
dotnet restore
dotnet ef database update --project src/DIYLibrary.Web
dotnet run --project src/DIYLibrary.Web

# Publish for the Pi
dotnet publish src/DIYLibrary.Web -c Release -r linux-arm64 --self-contained -o publish
```

On the Pi, install the `deploy/diylibrary.service` systemd unit and set Chromium to open `http://localhost:5000` in kiosk mode on boot.

## Roadmap

- [ ] Phase 1: Member barcode scan, RFID book scan, borrow and return with SQLite
- [ ] Phase 2: Touch kiosk UI and Chromium kiosk mode
- [ ] Phase 3: Admin area and Open Library import
- [ ] Phase 4: Overdue reminders, nightly backups, receipt printer, camera

## Design principles

The kiosk follows ideas from Don Norman's *The Design of Everyday Things*: clear feedback for every scan (sound, LED, on-screen confirmation), easy undo for a mistaken checkout or return, no hidden modes, and big, obvious touch targets.

## License

TBD
