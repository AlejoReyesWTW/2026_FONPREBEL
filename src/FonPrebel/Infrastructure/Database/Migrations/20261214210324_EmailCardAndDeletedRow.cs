using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FonPrebel.Infrastructure.Database.Migrations
{
    /// <summary>
    /// §2.9.3 r4 y r5 (spec 0.31): la tabla <c>EmailConfiguration</c> deja de ser una sola fila y pierde las
    /// columnas de SMTP. Se retira la restricción <c>CK_EmailConfiguration_SingleRow</c>, la clave pasa a
    /// autoincremento —una fila por cada correo que se haya puesto, para trazabilidad—, se quitan el servidor,
    /// el puerto, la seguridad y el remitente, y se agregan la marca de activo, el estado de la sesión de
    /// Outlook y su momento. La unicidad del correo activo la garantiza el índice único filtrado
    /// <c>IX_EmailConfiguration_IsActive</c> (<c>WHERE "IsActive" = 1</c>).
    /// </summary>
    public partial class EmailCardAndDeletedRow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EmailConfiguration_SingleRow",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "Host",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "Port",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "Security",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "SenderAddress",
                table: "EmailConfiguration");

            migrationBuilder.AlterColumn<int>(
                name: "Id",
                table: "EmailConfiguration",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INTEGER")
                .Annotation("Sqlite:Autoincrement", true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "EmailConfiguration",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SessionState",
                table: "EmailConfiguration",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SessionCheckedAtUtc",
                table: "EmailConfiguration",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailConfiguration_IsActive",
                table: "EmailConfiguration",
                column: "IsActive",
                unique: true,
                filter: "\"IsActive\" = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EmailConfiguration_IsActive",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "SessionState",
                table: "EmailConfiguration");

            migrationBuilder.DropColumn(
                name: "SessionCheckedAtUtc",
                table: "EmailConfiguration");

            migrationBuilder.AlterColumn<int>(
                name: "Id",
                table: "EmailConfiguration",
                type: "INTEGER",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INTEGER")
                .OldAnnotation("Sqlite:Autoincrement", true);

            migrationBuilder.AddColumn<string>(
                name: "Host",
                table: "EmailConfiguration",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Port",
                table: "EmailConfiguration",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Security",
                table: "EmailConfiguration",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SenderAddress",
                table: "EmailConfiguration",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmailConfiguration_SingleRow",
                table: "EmailConfiguration",
                sql: "\"Id\" = 1");
        }
    }
}
