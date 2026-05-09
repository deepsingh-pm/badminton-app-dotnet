using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BadmintonTournament.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameScorersJson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ScorersJson",
                table: "Games",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScorersJson",
                table: "Games");
        }
    }
}
