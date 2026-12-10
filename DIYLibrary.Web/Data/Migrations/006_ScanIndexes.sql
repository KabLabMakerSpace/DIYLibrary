-- Membership badges are stored uppercased. Equality can then use the unique
-- index. UPPER(BadgeBarcode) in the scan query cannot.
UPDATE Members
SET BadgeBarcode = UPPER(BadgeBarcode)
WHERE BadgeBarcode <> UPPER(BadgeBarcode);

-- An ISBN scan compares digits, ignoring hyphens and spaces. The expression
-- has to live in a column or SQLite scans every book on each scan.
ALTER TABLE Books ADD COLUMN IsbnDigits TEXT
    GENERATED ALWAYS AS (REPLACE(REPLACE(IFNULL(Isbn, ''), '-', ''), ' ', '')) VIRTUAL;

CREATE INDEX IX_Books_IsbnDigits ON Books (IsbnDigits);
