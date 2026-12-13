using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCollectionCoverCascade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_collection_covers",
                table: "collection_covers");

            migrationBuilder.AlterColumn<Guid>(
                name: "user_id",
                table: "collection_covers",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "id",
                table: "collection_covers",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            // The shared library row used to store an empty user id. It is now
            // represented by NULL so the foreign key can cascade for liked rows.
            migrationBuilder.Sql(
                "UPDATE collection_covers SET user_id = NULL " +
                "WHERE user_id = '00000000-0000-0000-0000-000000000000'::uuid;");

            migrationBuilder.AddPrimaryKey(
                name: "PK_collection_covers",
                table: "collection_covers",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "IX_collection_covers_scope",
                table: "collection_covers",
                column: "scope",
                unique: true,
                filter: "\"user_id\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_collection_covers_scope_user_id",
                table: "collection_covers",
                columns: new[] { "scope", "user_id" },
                unique: true,
                filter: "\"user_id\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_collection_covers_user_id",
                table: "collection_covers",
                column: "user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_collection_covers_users_user_id",
                table: "collection_covers",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_collection_covers_users_user_id",
                table: "collection_covers");

            migrationBuilder.DropPrimaryKey(
                name: "PK_collection_covers",
                table: "collection_covers");

            migrationBuilder.DropIndex(
                name: "IX_collection_covers_scope",
                table: "collection_covers");

            migrationBuilder.DropIndex(
                name: "IX_collection_covers_scope_user_id",
                table: "collection_covers");

            migrationBuilder.DropIndex(
                name: "IX_collection_covers_user_id",
                table: "collection_covers");

            migrationBuilder.DropColumn(
                name: "id",
                table: "collection_covers");

            migrationBuilder.AlterColumn<Guid>(
                name: "user_id",
                table: "collection_covers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_collection_covers",
                table: "collection_covers",
                columns: new[] { "scope", "user_id" });
        }
    }
}
