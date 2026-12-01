using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Brouj.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowIdFreeRegularBookingSignup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UQ_Customers_IdentityNumber",
                table: "Customers");

            migrationBuilder.AlterColumn<string>(
                name: "IdentityNumber",
                table: "Customers",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(64)",
                oldUnicode: false,
                oldMaxLength: 64);

            migrationBuilder.CreateIndex(
                name: "UQ_Customers_IdentityNumber",
                table: "Customers",
                column: "IdentityNumber",
                unique: true,
                filter: "[DeletedAt] IS NULL AND [IdentityNumber] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Customers] WHERE [IdentityNumber] IS NULL)
                    THROW 50001, 'Cannot restore the national ID requirement while customers without national IDs exist.', 1;
                """);

            migrationBuilder.DropIndex(
                name: "UQ_Customers_IdentityNumber",
                table: "Customers");

            migrationBuilder.AlterColumn<string>(
                name: "IdentityNumber",
                table: "Customers",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(64)",
                oldUnicode: false,
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UQ_Customers_IdentityNumber",
                table: "Customers",
                column: "IdentityNumber",
                unique: true,
                filter: "[DeletedAt] IS NULL");
        }
    }
}
