# Booking migration repair

Do not run this repair on an existing database until its owner has reviewed the
preflight results, taken a backup and approved the specific upgrade. No database
update is run automatically by application startup.

## Root cause and changes

The old chain converted text statuses directly to integers, added a fabricated
PersonCount default of 1, later dropped that count, and changed status back to text.
The empty AddBookingFieldLengths migration advanced the snapshot without repairing
the physical schema. Model/snapshot agreement therefore did not imply a usable database.

The new `20261213090000_RepairBookingSchema` migration repairs the actual columns.
It accepts enum names (case-insensitive, trimmed) and numeric strings 0-3, explicitly
mapping Pending=0, Confirmed=1, Cancelled=2 and Completed=3. BookingStatus now has
explicit numeric assignments. Unknown status values and references longer than 50
characters stop the migration with affected booking IDs; neither is truncated or guessed.

Three historical migrations have narrowly scoped corrections. A later migration
cannot prevent failure or data loss in earlier steps:

- AddBookingNumberValidation: validate status/reference values before explicit mapping.
- AddPersonCountToBooking: missing legacy counts are NULL rather than an invented 1.
- FixApplicationDbContextHasPendingChanges: no longer drops PersonCount (or adds zero
  counts in Down).

Applied migration IDs are unchanged. EF will NOT re-execute those steps for teammates
who already applied them. The new forward migration handles their actual schema,
including databases where the original column drop already happened. Historical
designer files are retained; the new migration has a frozen current-model target.
The model snapshot itself requires no change because it already describes the intended
booking schema. Do not edit the released BookingRepairSqlV1 helper in future; add a
new version if another repair is required.

## Passenger-count policy: no inference

PersonCount is reserved places (1-100), not the number of passenger forms completed.
A valid recorded count is preserved, including a count greater than the number of
traveller records. A count below the number of traveller records is rejected.

If the column is missing, the correction adds it as nullable, then stops if any
existing booking has an unknown count. A traveller-row count or TotalPrice divided
by today's travel price cannot establish the original reservation: passenger forms
may be incomplete, prices may change, and cancelled bookings still retain travellers.

The owner must establish missing/invalid counts from original reservation evidence
and explicitly approve any data correction separately. The repair NEVER fills them
with 0, 1, traveller count or a guessed price ratio. If the evidence is unavailable,
the affected records remain a blocker; do not bypass the guard.

Counts already lost by an earlier DROP cannot be recovered by code. Likewise,
previously defaulted counts of 1 cannot be distinguished from intentional one-person
reservations automatically; audit such legacy data before approval.

## Controlled upgrade procedure

1. Stop application writes and take a verified backup. Keep the application stopped
   until every required migration has completed; intermediate schema states are not
   a supported application target.
2. Select the intended database in your SQL client and run the READ-ONLY
   `scripts/booking-migration-preflight.sql`. It reports migration history, actual
   columns, unknown statuses, overlong references and booking/passenger data. Review
   all records if passenger-count provenance is uncertain.
3. Generate and review the EF migration SQL for the actual source/target migration.
   There must be no booking-row deletion, count-column drop or reference truncation.
   Earlier Travel length limits remain in the chain; review existing travel text
   against those limits if upgrading from before that migration. Do not disable
   MySQL strict mode to force narrowing conversions through.
4. Only with owner approval, apply the upgrade using an administrative migration
   account for that database. The SQL uses short-lived `__tbs_*_v1` procedures for
   conditional schema checks and `SIGNAL`; CREATE ROUTINE, ALTER ROUTINE (for DROP),
   EXECUTE, SELECT, UPDATE and required DDL permissions are needed. The application's
   normal runtime account does not need routine permissions.
5. If the count guard stops, no booking values have been changed by that corrective
   migration. A nullable PersonCount column and helper procedure can remain because
   MySQL DDL commits implicitly. Obtain verified counts and separate approval before
   changing records. Never remove migration-history entries to bypass this.
6. Retry after approved corrections. The SQL handles a previously added column and
   replaces its own helper procedure, so retrying does not duplicate columns.
7. Verify counts, mapped statuses, reference values, keys, indexes, users and travellers,
   then exercise booking create/read. Keep the backup until application checks pass.

Messages contain up to 128 characters and may show only the first affected IDs;
use the preflight query to review the full set. MySQL DDL is not transactionally
rolled back. A failed operation must be inspected, not treated as an automatic reset.
The new migration deliberately rejects Down: dropping newly recovered counts is not
a safe rollback. Restore a reviewed backup or design a specific forward correction.

See [MySQL implicit-commit behavior](https://dev.mysql.com/doc/refman/8.0/en/implicit-commit.html).

## Automated verification

The ordinary suite includes an offline MySQL model/snapshot and generated-SQL check.
Real migration tests are skipped unless BOTH opt-in variables are set:

```sh
TBS_ALLOW_TEST_DATABASE_CREATION=1 \
TBS_MIGRATION_TEST_SERVER='Server=/path/to/disposable/mysql.sock;User ID=root;Pooling=false;' \
dotnet test TravelBookingSystem.Tests/TravelBookingSystem.Tests.csproj \
  --filter FullyQualifiedName~BookingMigrationTests
```

Use only a dedicated disposable server. The server connection must have no Database
value. Tests create unique `tbs_mig_*` schemas; they never use application secrets or
travel_booking_db and leave the schemas for inspection. No application database is
deleted or reset. Tests cover fresh installation, initial/populated upgrades, already
applied legacy history, missing counts and safe retry, all enum values, unknown statuses,
overlong references, invalid counts, preserved password hashes/memberships, booking
references/prices, travellers, FK/index definitions, and real BookingService creation/read.
