using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lingarr.Migrations.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddEmbeddedSubtitleMeasurements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "dialogue_entry_count",
                table: "embedded_subtitles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "entry_count",
                table: "embedded_subtitles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "measured_media_fingerprint",
                table: "embedded_subtitles",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "dialogue_entry_count",
                table: "embedded_subtitles");

            migrationBuilder.DropColumn(
                name: "entry_count",
                table: "embedded_subtitles");

            migrationBuilder.DropColumn(
                name: "measured_media_fingerprint",
                table: "embedded_subtitles");
        }
    }
}
