-- Books are identified by the barcode a USB scanner types in (an ISBN or the
-- same digits with hyphens). RFID tag ids are not used.
-- Assigned-book librarian sign-in depended on that unique tag. Librarians
-- sign in by scanning their membership badge, so LibrarianMemberId goes too.
-- SQLite cannot DROP COLUMN a UNIQUE column, so Books is rebuilt. The runner
-- turns foreign keys off around this script so the old table can be dropped
-- while loans and events still reference it. Rows, ids, and loans stay.

DROP INDEX IF EXISTS IX_Books_LibrarianMember;

CREATE TABLE Books_new (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Isbn TEXT NULL,
    Title TEXT NOT NULL,
    Author TEXT NULL,
    CoverUrl TEXT NULL,
    CopyNumber INTEGER NOT NULL DEFAULT 1 CHECK (CopyNumber >= 1),
    Status TEXT NOT NULL DEFAULT 'Available' CHECK (Status IN ('Available', 'OnLoan')),
    AddedAt TEXT NOT NULL
);

INSERT INTO Books_new (Id, Isbn, Title, Author, CoverUrl, CopyNumber, Status, AddedAt)
SELECT Id, Isbn, Title, Author, CoverUrl, CopyNumber, Status, AddedAt
FROM Books;

DROP TABLE Books;

ALTER TABLE Books_new RENAME TO Books;
