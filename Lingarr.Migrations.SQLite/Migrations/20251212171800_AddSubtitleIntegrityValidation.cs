using Microsoft.EntityFrameworkCore.Migrations;

namespace Lingarr.Migrations.SQLite.Migrations
{
    public partial class AddSubtitleIntegrityValidation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Plain SQL: this migration's Designer file has no model, which InsertData requires.
            migrationBuilder.Sql(
                "INSERT OR IGNORE INTO settings (key, value) VALUES ('subtitle_integrity_validation_enabled', 'false');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DELETE FROM settings WHERE key = 'subtitle_integrity_validation_enabled';");
        }
    }
}
