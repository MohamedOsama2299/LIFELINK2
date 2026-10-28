using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddDonationRequestToBloodDonation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DonationRequestId",
                table: "BloodDonations",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_DonationRequestId",
                table: "BloodDonations",
                column: "DonationRequestId");

            migrationBuilder.AddForeignKey(
                name: "FK_BloodDonations_DonationRequests_DonationRequestId",
                table: "BloodDonations",
                column: "DonationRequestId",
                principalTable: "DonationRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BloodDonations_DonationRequests_DonationRequestId",
                table: "BloodDonations");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_DonationRequestId",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "DonationRequestId",
                table: "BloodDonations");
        }
    }
}
