using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddBloodBatchesAndAppointmentSlotLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AppointmentSlotId",
                table: "BloodDonations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DonorUserId",
                table: "AppointmentSlots",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BloodBatches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    HospitalId = table.Column<int>(type: "int", nullable: false),
                    BloodType = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    Units = table.Column<int>(type: "int", nullable: false),
                    CollectedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsExpired = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BloodBatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BloodBatches_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_AppointmentSlotId",
                table: "BloodDonations",
                column: "AppointmentSlotId");

            migrationBuilder.CreateIndex(
                name: "IX_AppointmentSlots_DonorUserId",
                table: "AppointmentSlots",
                column: "DonorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodBatches_HospitalId_BloodType_ExpiresAtUtc",
                table: "BloodBatches",
                columns: new[] { "HospitalId", "BloodType", "ExpiresAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_AppointmentSlots_Users_DonorUserId",
                table: "AppointmentSlots",
                column: "DonorUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_BloodDonations_AppointmentSlots_AppointmentSlotId",
                table: "BloodDonations",
                column: "AppointmentSlotId",
                principalTable: "AppointmentSlots",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppointmentSlots_Users_DonorUserId",
                table: "AppointmentSlots");

            migrationBuilder.DropForeignKey(
                name: "FK_BloodDonations_AppointmentSlots_AppointmentSlotId",
                table: "BloodDonations");

            migrationBuilder.DropTable(
                name: "BloodBatches");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_AppointmentSlotId",
                table: "BloodDonations");

            migrationBuilder.DropIndex(
                name: "IX_AppointmentSlots_DonorUserId",
                table: "AppointmentSlots");

            migrationBuilder.DropColumn(
                name: "AppointmentSlotId",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "DonorUserId",
                table: "AppointmentSlots");
        }
    }
}
