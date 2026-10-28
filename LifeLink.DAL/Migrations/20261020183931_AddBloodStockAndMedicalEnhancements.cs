using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddBloodStockAndMedicalEnhancements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "MedicalHistory",
                table: "Users",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                table: "DonationRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsVerifiedByHospital",
                table: "BloodDonations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerifiedAt",
                table: "BloodDonations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VerifiedByHospitalId",
                table: "BloodDonations",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BloodStocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    HospitalId = table.Column<int>(type: "int", nullable: false),
                    BloodType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    QuantityUnits = table.Column<int>(type: "int", nullable: false),
                    LastUpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BloodStocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BloodStocks_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_VerifiedByHospitalId",
                table: "BloodDonations",
                column: "VerifiedByHospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodStocks_HospitalId_BloodType",
                table: "BloodStocks",
                columns: new[] { "HospitalId", "BloodType" });

            migrationBuilder.AddForeignKey(
                name: "FK_BloodDonations_Hospitals_VerifiedByHospitalId",
                table: "BloodDonations",
                column: "VerifiedByHospitalId",
                principalTable: "Hospitals",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BloodDonations_Hospitals_VerifiedByHospitalId",
                table: "BloodDonations");

            migrationBuilder.DropTable(
                name: "BloodStocks");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_VerifiedByHospitalId",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "MedicalHistory",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "DonationRequests");

            migrationBuilder.DropColumn(
                name: "IsVerifiedByHospital",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "VerifiedByHospitalId",
                table: "BloodDonations");
        }
    }
}
