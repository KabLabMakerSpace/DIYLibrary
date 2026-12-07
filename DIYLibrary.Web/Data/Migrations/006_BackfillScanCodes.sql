-- 005_DropRfid.sql removed RfidTagId. A copy whose only scan code was that tag
-- now has a blank Isbn, so the kiosk cannot check it out or return an open loan,
-- and the old tag value is not in the table anymore.
-- Give each blank copy an internal barcode that is not already in use, compared
-- the same way a scan is: trimmed and case-insensitive. Prefer B- plus the id.
-- If that code is already on another copy, use B-{id}-1, B-{id}-2, and so on.
-- A librarian can replace the code from the book page once the copy is relabeled.

UPDATE Books
SET Isbn = (
    SELECT candidate
    FROM (
        WITH RECURSIVE seq(n) AS (
            SELECT 0
            UNION ALL
            SELECT n + 1 FROM seq WHERE n < 40
        )
        SELECT CASE
                   WHEN seq.n = 0 THEN 'B-' || Books.Id
                   ELSE 'B-' || Books.Id || '-' || seq.n
               END AS candidate,
               seq.n AS n
        FROM seq
    ) options
    WHERE NOT EXISTS (
        SELECT 1
        FROM Books existing
        WHERE existing.Id != Books.Id
          AND UPPER(TRIM(IFNULL(existing.Isbn, ''))) = UPPER(options.candidate)
    )
    ORDER BY n
    LIMIT 1
)
WHERE Isbn IS NULL OR TRIM(Isbn) = '';
