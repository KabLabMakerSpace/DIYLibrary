-- DIYLibrary initial schema.
-- Dates are ISO 8601 text in UTC. A book has at most one open loan.

CREATE TABLE Members (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    CardBarcode TEXT NOT NULL UNIQUE,
    PinHash TEXT NULL,
    Email TEXT NULL,
    Phone TEXT NULL,
    IsActive INTEGER NOT NULL DEFAULT 1 CHECK (IsActive IN (0, 1)),
    CreatedAt TEXT NOT NULL
);

CREATE TABLE Books (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Isbn TEXT NULL,
    Title TEXT NOT NULL,
    Author TEXT NULL,
    CoverUrl TEXT NULL,
    CopyNumber INTEGER NOT NULL DEFAULT 1 CHECK (CopyNumber >= 1),
    RfidTagId TEXT NULL UNIQUE,
    Status TEXT NOT NULL DEFAULT 'Available' CHECK (Status IN ('Available', 'OnLoan')),
    AddedAt TEXT NOT NULL
);

CREATE TABLE Loans (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    BookId INTEGER NOT NULL REFERENCES Books (Id),
    MemberId INTEGER NOT NULL REFERENCES Members (Id),
    CheckedOutAt TEXT NOT NULL,
    DueAt TEXT NOT NULL,
    ReturnedAt TEXT NULL,
    CHECK (ReturnedAt IS NULL OR ReturnedAt >= CheckedOutAt)
);

-- Partial unique index: one open loan per book.
CREATE UNIQUE INDEX IX_Loans_OneOpenPerBook ON Loans (BookId) WHERE ReturnedAt IS NULL;

CREATE INDEX IX_Loans_Member_Open ON Loans (MemberId) WHERE ReturnedAt IS NULL;

CREATE TABLE Events (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Timestamp TEXT NOT NULL,
    Type TEXT NOT NULL,
    MemberId INTEGER NULL REFERENCES Members (Id),
    BookId INTEGER NULL REFERENCES Books (Id),
    Details TEXT NULL
);

CREATE INDEX IX_Events_Timestamp ON Events (Timestamp);
