using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FonPrebel.Infrastructure.Database.Migrations
{
    /// <summary>
    /// §2.9.3 r7 y §2.30 r17 (spec 0.34, S81): la tabla <c>EmailConfiguration</c> gana la columna opcional
    /// <c>Cc</c> con la Copia (CC) visible del correo activo, separada por <c>;</c> o <c>,</c>.
    /// </summary>
    public partial class AddEmailCc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Cc",
                table: "EmailConfiguration",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Cc",
                table: "EmailConfiguration");
        }
    }
}
