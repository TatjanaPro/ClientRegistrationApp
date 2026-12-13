using Microsoft.EntityFrameworkCore.Migrations;

namespace TravelBookingSystem.Migrations;

public partial class RepairBookingSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        => migrationBuilder.Sql(BookingRepairSqlV1.RepairBookings, suppressTransaction: true);

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException(
            "Booking schema repair is forward-only. Restore a reviewed backup rather than dropping passenger counts.");
}
