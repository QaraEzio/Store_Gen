using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrocerySaaS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                table: "tenants",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                table: "tenants",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "tenants",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                defaultValue: "USD");

            migrationBuilder.AddColumn<string>(
                name: "LogoPath",
                table: "tenants",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrimaryColor",
                table: "tenants",
                type: "character varying(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#166534");

            migrationBuilder.AddColumn<string>(
                name: "SecondaryColor",
                table: "tenants",
                type: "character varying(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#f59e0b");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContactEmail",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "LogoPath",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "PrimaryColor",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "SecondaryColor",
                table: "tenants");
        }
    }
}
