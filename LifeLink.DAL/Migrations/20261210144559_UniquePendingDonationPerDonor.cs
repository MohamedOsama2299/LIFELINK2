using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class UniquePendingDonationPerDonor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations",
                column: "UserId",
                unique: true,
                filter: "[Status] = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations",
                column: "UserId");
        }
    }
}
