-- A catalog copy may be assigned to one librarian as a scan credential.
-- Scanning that copy's RFID tag at the kiosk signs that librarian in.
-- An ISBN is not a credential: it is printed on the book and can match several copies.
-- NULL means an ordinary catalog copy. A loan does not make a book a credential.

ALTER TABLE Books ADD COLUMN LibrarianMemberId INTEGER NULL REFERENCES Members (Id);

CREATE INDEX IX_Books_LibrarianMember
    ON Books (LibrarianMemberId)
    WHERE LibrarianMemberId IS NOT NULL;
