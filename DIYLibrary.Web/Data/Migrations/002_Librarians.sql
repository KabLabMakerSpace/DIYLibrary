-- Librarians are members with IsLibrarian = 1. They open the admin area by scanning
-- their own membership badge, which replaces the shared staff PIN.
-- Members.PinHash was never used, so it goes too.

ALTER TABLE Members ADD COLUMN IsLibrarian INTEGER NOT NULL DEFAULT 0 CHECK (IsLibrarian IN (0, 1));

ALTER TABLE Members DROP COLUMN PinHash;
