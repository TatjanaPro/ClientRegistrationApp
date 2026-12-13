namespace TravelBookingSystem.Migrations;

// Freeze this version after release; historical migrations depend on its behavior.
internal static class BookingRepairSqlV1
{
    private const string ValidateStatusesAndNumbers = """
        IF EXISTS (
            SELECT 1 FROM `Bookings`
            WHERE `Status` IS NULL OR BINARY LOWER(TRIM(CAST(`Status` AS CHAR)))
                NOT IN ('pending', 'confirmed', 'cancelled', 'completed', '0', '1', '2', '3')
        ) THEN
            SELECT LEFT(CONCAT('Booking repair: unknown status; booking IDs: ',
                GROUP_CONCAT(`Id` ORDER BY `Id` SEPARATOR ',')), 128) INTO diagnostic
            FROM `Bookings`
            WHERE `Status` IS NULL OR BINARY LOWER(TRIM(CAST(`Status` AS CHAR)))
                NOT IN ('pending', 'confirmed', 'cancelled', 'completed', '0', '1', '2', '3');
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = diagnostic;
        END IF;

        IF EXISTS (SELECT 1 FROM `Bookings` WHERE `BookingNumber` IS NULL OR CHAR_LENGTH(`BookingNumber`) > 50) THEN
            SELECT LEFT(CONCAT('Booking repair: reference exceeds 50 characters or is NULL; booking IDs: ',
                GROUP_CONCAT(`Id` ORDER BY `Id` SEPARATOR ',')), 128) INTO diagnostic
            FROM `Bookings` WHERE `BookingNumber` IS NULL OR CHAR_LENGTH(`BookingNumber`) > 50;
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = diagnostic;
        END IF;
        """;

    private const string MapStatuses = """
        UPDATE `Bookings`
        SET `Status` = CASE BINARY LOWER(TRIM(CAST(`Status` AS CHAR)))
            WHEN 'pending' THEN 0 WHEN '0' THEN 0
            WHEN 'confirmed' THEN 1 WHEN '1' THEN 1
            WHEN 'cancelled' THEN 2 WHEN '2' THEN 2
            WHEN 'completed' THEN 3 WHEN '3' THEN 3
        END;
        """;

    public static string NormalizeLegacyStatuses => $$"""
        DROP PROCEDURE IF EXISTS `__tbs_normalize_booking_status_v1`;
        CREATE PROCEDURE `__tbs_normalize_booking_status_v1`()
        BEGIN
            DECLARE diagnostic VARCHAR(128);
            {{ValidateStatusesAndNumbers}}
            {{MapStatuses}}
            ALTER TABLE `Bookings` MODIFY COLUMN `Status` int NOT NULL;
        END;
        CALL `__tbs_normalize_booking_status_v1`();
        DROP PROCEDURE `__tbs_normalize_booking_status_v1`;
        """;

    public static string RepairBookings => $$"""
        DROP PROCEDURE IF EXISTS `__tbs_repair_bookings_v1`;
        CREATE PROCEDURE `__tbs_repair_bookings_v1`()
        BEGIN
            DECLARE diagnostic VARCHAR(128);
            {{ValidateStatusesAndNumbers}}

            IF NOT EXISTS (
                SELECT 1 FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Bookings' AND COLUMN_NAME = 'PersonCount'
            ) THEN
                -- NULL records a lost count, rather than inventing a reservation for one person.
                ALTER TABLE `Bookings` ADD COLUMN `PersonCount` int NULL;
            END IF;

            IF EXISTS (
                SELECT 1 FROM `Bookings` b
                WHERE b.`PersonCount` IS NULL OR b.`PersonCount` < 1 OR b.`PersonCount` > 100
                    OR b.`PersonCount` < (SELECT COUNT(*) FROM `Travellers` t WHERE t.`BookingId` = b.`Id`)
            ) THEN
                SELECT LEFT(CONCAT('Booking repair: verify PersonCount (1-100, >= travellers); booking IDs: ',
                    GROUP_CONCAT(b.`Id` ORDER BY b.`Id` SEPARATOR ',')), 128) INTO diagnostic
                FROM `Bookings` b
                WHERE b.`PersonCount` IS NULL OR b.`PersonCount` < 1 OR b.`PersonCount` > 100
                    OR b.`PersonCount` < (SELECT COUNT(*) FROM `Travellers` t WHERE t.`BookingId` = b.`Id`);
                SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = diagnostic;
            END IF;

            {{MapStatuses}}
            ALTER TABLE `Bookings`
                MODIFY COLUMN `PersonCount` int NOT NULL,
                MODIFY COLUMN `Status` int NOT NULL,
                MODIFY COLUMN `BookingNumber` varchar(50) NOT NULL;
        END;
        CALL `__tbs_repair_bookings_v1`();
        DROP PROCEDURE `__tbs_repair_bookings_v1`;
        """;
}
