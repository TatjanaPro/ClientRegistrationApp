-- READ ONLY. Select the intended database explicitly in your SQL client first.
-- This file neither selects travel_booking_db nor modifies rows/schema/history.
SELECT DATABASE() AS SelectedDatabase, VERSION() AS MySqlVersion;
SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId;
SELECT COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE
FROM information_schema.COLUMNS
WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Bookings'
ORDER BY ORDINAL_POSITION;

SELECT Id, BookingNumber, Status
FROM Bookings
WHERE Status IS NULL OR BINARY LOWER(TRIM(CAST(Status AS CHAR)))
    NOT IN ('pending', 'confirmed', 'cancelled', 'completed', '0', '1', '2', '3');

SELECT Id, BookingNumber, CHAR_LENGTH(BookingNumber) AS ReferenceLength
FROM Bookings WHERE BookingNumber IS NULL OR CHAR_LENGTH(BookingNumber) > 50;

-- Includes PersonCount automatically if the column exists. PassengerRows is a lower
-- bound only. CurrentPrice may differ from the historical booked price: do NOT infer
-- a lost count from these values. Use the original reservation/customer evidence.
SELECT b.*, COALESCE(t.PassengerRows, 0) AS PassengerRows,
       tr.PricePerPerson AS CurrentPrice
FROM Bookings b
JOIN Travels tr ON tr.Id = b.TravelId
LEFT JOIN (SELECT BookingId, COUNT(*) AS PassengerRows FROM Travellers GROUP BY BookingId) t
    ON t.BookingId = b.Id
ORDER BY b.Id;
