using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AuditSecurityAndIntegrityFixes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_NationalId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_BloodInventories_HospitalId",
                table: "BloodInventories");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations");

            migrationBuilder.AlterColumn<string>(
                name: "NationalId",
                table: "Users",
                type: "nvarchar(14)",
                maxLength: 14,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(14)",
                oldMaxLength: 14);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "BloodType",
                table: "BloodInventories",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<int>(
                name: "TargetHospitalId",
                table: "BloodDonations",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Users_NationalId",
                table: "Users",
                column: "NationalId",
                unique: true,
                filter: "[NationalId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BloodInventories_HospitalId_BloodType",
                table: "BloodInventories",
                columns: new[] { "HospitalId", "BloodType" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_TargetHospitalId",
                table: "BloodDonations",
                column: "TargetHospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations",
                column: "UserId",
                unique: true,
                filter: "[Status] IN ('Pending', 'Scheduled', 'In-Transit', 'Active') AND [IsDeleted] = 0");

            migrationBuilder.AddForeignKey(
                name: "FK_BloodDonations_Hospitals_TargetHospitalId",
                table: "BloodDonations",
                column: "TargetHospitalId",
                principalTable: "Hospitals",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BloodDonations_Hospitals_TargetHospitalId",
                table: "BloodDonations");

            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_NationalId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_BloodInventories_HospitalId_BloodType",
                table: "BloodInventories");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_TargetHospitalId",
                table: "BloodDonations");

            migrationBuilder.DropIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations");

            migrationBuilder.DropColumn(
                name: "TargetHospitalId",
                table: "BloodDonations");

            migrationBuilder.AlterColumn<string>(
                name: "NationalId",
                table: "Users",
                type: "nvarchar(14)",
                maxLength: 14,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(14)",
                oldMaxLength: 14,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "BloodType",
                table: "BloodInventories",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.CreateIndex(
                name: "IX_Users_NationalId",
                table: "Users",
                column: "NationalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BloodInventories_HospitalId",
                table: "BloodInventories",
                column: "HospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_BloodDonations_UserId",
                table: "BloodDonations",
                column: "UserId",
                unique: true,
                filter: "[Status] = 'Pending'");
        }
    }
}
