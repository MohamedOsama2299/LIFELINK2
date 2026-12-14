using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class FixAuditSecurityAndConcurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_AppointmentSlotId",
                table: "BloodDonations");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_DonationRequestId",
                table: "BloodDonations");

            migrationBuilder.AddColumn<int>(
                name: "TokenVersion",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "DonationRequests",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "BloodDonations",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "BloodBatches",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_AppointmentSlotId",
                table: "BloodDonations",
                column: "AppointmentSlotId",
                unique: true,
                filter: "[AppointmentSlotId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_DonationRequestId",
                table: "BloodDonations",
                column: "DonationRequestId",
                unique: true,
                filter: "[DonationRequestId] IS NOT NULL AND [Status] IN ('Pending', 'Scheduled', 'In-Transit', 'Active') AND [IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_AppointmentSlotId",
                table: "BloodDonations");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_DonationRequestId",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "TokenVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "DonationRequests");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "BloodBatches");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_AppointmentSlotId",
                table: "BloodDonations",
                column: "AppointmentSlotId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_DonationRequestId",
                table: "BloodDonations",
                column: "DonationRequestId");
        }
    }
}
