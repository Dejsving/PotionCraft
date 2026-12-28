using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PotionCraft.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddCharacterOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "PlayerCharacters",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlayerCharacters_OwnerId",
                table: "PlayerCharacters",
                column: "OwnerId");

            migrationBuilder.AddForeignKey(
                name: "FK_PlayerCharacters_AspNetUsers_OwnerId",
                table: "PlayerCharacters",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PlayerCharacters_AspNetUsers_OwnerId",
                table: "PlayerCharacters");

            migrationBuilder.DropIndex(
                name: "IX_PlayerCharacters_OwnerId",
                table: "PlayerCharacters");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "PlayerCharacters");
        }
    }
}
