using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PotionCraft.Repository.Migrations
{
    /// <inheritdoc />
    public partial class RestrictCharacterOwnerDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PlayerCharacters_AspNetUsers_OwnerId",
                table: "PlayerCharacters");

            migrationBuilder.AddForeignKey(
                name: "FK_PlayerCharacters_AspNetUsers_OwnerId",
                table: "PlayerCharacters",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PlayerCharacters_AspNetUsers_OwnerId",
                table: "PlayerCharacters");

            migrationBuilder.AddForeignKey(
                name: "FK_PlayerCharacters_AspNetUsers_OwnerId",
                table: "PlayerCharacters",
                column: "OwnerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
