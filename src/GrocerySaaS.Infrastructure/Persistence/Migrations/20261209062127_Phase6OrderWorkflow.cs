using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GrocerySaaS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase6OrderWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConcurrencyStamp",
                table: "customer_orders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "DeliveryManId",
                table: "customer_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "customer_orders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InventoryCommitted",
                table: "customer_orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "InventoryRestored",
                table: "customer_orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAtUtc",
                table: "customer_orders",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.Sql("UPDATE customer_orders SET \"UpdatedAtUtc\" = \"CreatedAtUtc\", \"ConcurrencyStamp\" = md5(random()::text || clock_timestamp()::text || \"Id\"::text)");

            migrationBuilder.CreateTable(
                name: "customer_order_status_history",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ActorRole = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_order_status_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_customer_order_status_history_customer_orders_TenantId_Orde~",
                        columns: x => new { x.TenantId, x.OrderId },
                        principalTable: "customer_orders",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("INSERT INTO customer_order_status_history (\"Id\", \"TenantId\", \"OrderId\", \"EventType\", \"Status\", \"ActorRole\", \"ActorUserId\", \"ActorName\", \"Note\", \"CreatedAtUtc\") SELECT gen_random_uuid(), \"TenantId\", \"Id\", 'StatusChanged', \"Status\", 'System', NULL, 'Order history', 'Current status recorded during Phase 6 rollout.', \"CreatedAtUtc\" FROM customer_orders");

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_DeliveryManId", 
                table: "customer_orders",
                column: "DeliveryManId");

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_TenantId_DeliveryManId_Status",
                table: "customer_orders",
                columns: new[] { "TenantId", "DeliveryManId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_TenantId_Status_CreatedAtUtc",
                table: "customer_orders",
                columns: new[] { "TenantId", "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_order_status_history_TenantId_OrderId_CreatedAtUtc",
                table: "customer_order_status_history",
                columns: new[] { "TenantId", "OrderId", "CreatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_customer_orders_AspNetUsers_DeliveryManId",
                table: "customer_orders",
                column: "DeliveryManId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_customer_orders_AspNetUsers_DeliveryManId",
                table: "customer_orders");

            migrationBuilder.DropTable(
                name: "customer_order_status_history");

            migrationBuilder.DropIndex(
                name: "IX_customer_orders_DeliveryManId",
                table: "customer_orders");

            migrationBuilder.DropIndex(
                name: "IX_customer_orders_TenantId_DeliveryManId_Status",
                table: "customer_orders");

            migrationBuilder.DropIndex(
                name: "IX_customer_orders_TenantId_Status_CreatedAtUtc",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "ConcurrencyStamp",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "DeliveryManId",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "InventoryCommitted",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "InventoryRestored",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "customer_orders");
        }
    }
}
