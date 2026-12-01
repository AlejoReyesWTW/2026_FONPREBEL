using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FonPrebel.Infrastructure.Database.Migrations
{
    /// <summary>
    /// §2.28 regla 10: la corrida guarda la ruta del respaldo que usó al escribir la PLANILLA, junto con la ruta
    /// original del archivo. Sin ese dato, restaurar al cancelar sería una adivinanza entre varios respaldos del
    /// mismo nombre. Son dos columnas opcionales: una ejecución que no escribió no las tiene, y esa ausencia es
    /// justamente la prueba de que el original nunca se tocó.
    /// </summary>
    public partial class AddPlanillaRestorePoint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PlanillaBackupPath",
                table: "BatchExecution",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlanillaPath",
                table: "BatchExecution",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlanillaBackupPath",
                table: "BatchExecution");

            migrationBuilder.DropColumn(
                name: "PlanillaPath",
                table: "BatchExecution");
        }
    }
}
