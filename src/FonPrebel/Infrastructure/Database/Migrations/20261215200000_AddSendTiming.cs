using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FonPrebel.Infrastructure.Database.Migrations
{
    /// <summary>
    /// S106 (T54): <c>BatchRecipient</c> guarda el inicio y la duración del último intento de envío. Las dos
    /// columnas son opcionales, así que las filas anteriores quedan con sus tiempos en nulo.
    /// </summary>
    public partial class AddSendTiming : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LastSendDurationMs",
                table: "BatchRecipient",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSendStartedAtUtc",
                table: "BatchRecipient",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastSendDurationMs",
                table: "BatchRecipient");

            migrationBuilder.DropColumn(
                name: "LastSendStartedAtUtc",
                table: "BatchRecipient");
        }
    }
}
