-- 005_DropRfid.sql removed RfidTagId. A copy whose only scan code was that tag
-- now has a blank Isbn, so the kiosk cannot check it out or return an open loan,
-- and the old tag value is not in the table anymore.
-- Give each of those copies a unique internal barcode, B- plus its id, which a
-- librarian can replace from the book page once the copy is relabeled.

UPDATE Books
SET Isbn = 'B-' || Id
WHERE Isbn IS NULL OR TRIM(Isbn) = '';
