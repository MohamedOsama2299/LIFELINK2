using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddPublicCodeForNewRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PublicCode",
                table: "Users",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublicCode",
                table: "Hospitals",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublicCode",
                table: "DonationRequests",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublicCode",
                table: "BloodDonations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_PublicCode",
                table: "Users",
                column: "PublicCode",
                unique: true,
                filter: "[PublicCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Hospitals_PublicCode",
                table: "Hospitals",
                column: "PublicCode",
                unique: true,
                filter: "[PublicCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DonationRequests_PublicCode",
                table: "DonationRequests",
                column: "PublicCode",
                unique: true,
                filter: "[PublicCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_PublicCode",
                table: "BloodDonations",
                column: "PublicCode",
                unique: true,
                filter: "[PublicCode] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_PublicCode",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Hospitals_PublicCode",
                table: "Hospitals");

            migrationBuilder.DropIndex(
                name: "IX_DonationRequests_PublicCode",
                table: "DonationRequests");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_PublicCode",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "PublicCode",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PublicCode",
                table: "Hospitals");

            migrationBuilder.DropColumn(
                name: "PublicCode",
                table: "DonationRequests");

            migrationBuilder.DropColumn(
                name: "PublicCode",
                table: "BloodDonations");
        }
    }
}
