using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrocerySaaS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase4DeliveryAndCustomerManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DeliveryAreaId",
                table: "AspNetUsers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "delivery_areas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DeliveryFee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    MinimumOrderAmount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_areas", x => x.Id);
                    table.UniqueConstraint("AK_delivery_areas_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_delivery_areas_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_orders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryAreaId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrderNumber = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ItemCount = table.Column<int>(type: "integer", nullable: false),
                    Subtotal = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    DeliveryFee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_orders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_customer_orders_AspNetUsers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_orders_delivery_areas_TenantId_DeliveryAreaId",
                        columns: x => new { x.TenantId, x.DeliveryAreaId },
                        principalTable: "delivery_areas",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_TenantId_DeliveryAreaId",
                table: "AspNetUsers",
                columns: new[] { "TenantId", "DeliveryAreaId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_CustomerId",
                table: "customer_orders",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_TenantId_CustomerId_CreatedAtUtc",
                table: "customer_orders",
                columns: new[] { "TenantId", "CustomerId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_TenantId_DeliveryAreaId",
                table: "customer_orders",
                columns: new[] { "TenantId", "DeliveryAreaId" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_TenantId_OrderNumber",
                table: "customer_orders",
                columns: new[] { "TenantId", "OrderNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_delivery_areas_TenantId_SortOrder_Name",
                table: "delivery_areas",
                columns: new[] { "TenantId", "SortOrder", "Name" });

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_delivery_areas_TenantId_DeliveryAreaId",
                table: "AspNetUsers",
                columns: new[] { "TenantId", "DeliveryAreaId" },
                principalTable: "delivery_areas",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_delivery_areas_TenantId_DeliveryAreaId",
                table: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "customer_orders");

            migrationBuilder.DropTable(
                name: "delivery_areas");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_TenantId_DeliveryAreaId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DeliveryAreaId",
                table: "AspNetUsers");
        }
    }
}
