using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Escritor del Consolidado 2 con OpenXml (Anexo H.6 y tareas A31 y A32).
///
/// La escritura es segura por contrato: primero se crea un respaldo verificado del original, después se
/// modifica una copia temporal en la misma carpeta, después se verifica lo escrito contra el plan y solo
/// entonces se reemplaza el original en un solo paso.
/// </summary>
/// <remarks>
/// El original nunca se abre para escribir: los datos de dinero no admiten un archivo a medio escribir. Si
/// algo falla en el camino —el respaldo, la escritura o la verificación— el original queda intacto y el
/// temporal se descarta. Un grupo que quedó intacto por una incongruencia simplemente no viene en el plan y
/// sus celdas no se tocan (S55).
/// </remarks>
public sealed class OpenXmlWorkbookWriter : IWorkbookWriter
{
    private readonly IWorkbookBackup _backup;
    private readonly IWorkbookWriteVerifier _verifier;

    /// <summary>Escritor con el respaldo y la verificación del producto.</summary>
    public OpenXmlWorkbookWriter()
        : this(new WorkbookBackup(), new OpenXmlWorkbookWriteVerifier())
    {
    }

    /// <summary>Escritor con respaldo y verificación propios, para las pruebas y para el ensayo.</summary>
    public OpenXmlWorkbookWriter(IWorkbookBackup backup, IWorkbookWriteVerifier verifier)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentNullException.ThrowIfNull(verifier);

        _backup = backup;
        _verifier = verifier;
    }

    /// <summary>
    /// S158: aplica el plan sin lote registrado —la herramienta de ensayo de consola—: el respaldo va con la misma
    /// estructura de S158 bajo la salida local de la aplicación (<c>%LOCALAPPDATA%\FonPrebel\Salida\Respaldo\
    /// AAAA\MES\DÍA\Respaldos.xlsx</c>) y nunca junto a la PLANILLA.
    /// La corrida de la aplicación usa la sobrecarga con la ruta del respaldo de su lote.
    /// </summary>
    public WorkbookWriteResult Apply(string path, WorkbookSheet target, PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(target);

        string localSalida = new FonPrebel.Infrastructure.FileStorage.AppPaths().SalidaDirectory;

        return Apply(path, target, plan, BatchFolderResolver.BackupFolder(localSalida, DateTime.Now));
    }

    /// <inheritdoc />
    /// <param name="backupFolder">
    /// S158 y S164: ruta exacta del respaldo que le entrega la corrida, la de
    /// <see cref="BatchFolderResolver.BackupPath"/> —el nombre del archivo de insumos con el código del lote al
    /// final, dentro de <c>&lt;raíz&gt;\Respaldo\AAAA\MES\DÍA\</c>—. Si lo que llega es una carpeta, el respaldo se
    /// llama <c>Respaldos.xlsx</c> dentro de ella. Ya no se respalda junto a la PLANILLA.
    /// </param>
    public WorkbookWriteResult Apply(
        string path,
        WorkbookSheet target,
        PlanillaFillPlan plan,
        string backupFolder)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(plan);

        ValidatePlan(target, plan);

        string fileName = System.IO.Path.GetFileName(path);

        // 1. Respaldo obligatorio y verificado, en la carpeta «Respaldo» de la raíz de salida (S158). Si no se
        //    puede crear, la corrida se detiene acá y el original no se tocó.
        WorkbookBackupResult backup = _backup.Create(path, backupFolder);

        // 2. El trabajo se hace sobre un temporal en la misma carpeta: el original no se abre para escribir y
        //    nunca se puede observar a medio escribir. Antes de crear el temporal se recogen los que pudo dejar
        //    una corrida que murió con el proceso cerrado a mitad de la escritura.
        AtomicFileReplacement.TrySweepStaleTemporaries(path);
        string temporary = AtomicFileReplacement.TemporaryPathNextTo(path);

        try
        {
            CopyOriginal(path, temporary);

            WorkbookWriteResult written = OpenXmlWorkbookSheetEditor.ApplyTo(temporary, fileName, target, plan);

            // 3. Verificación posterior (A31): lo planeado está y nada más cambió.
            WorkbookVerification verification = _verifier.Verify(temporary, path, target, plan);

            if (!verification.Succeeded)
            {
                throw new WorkbookWriteException(VerificationFailure(fileName, verification));
            }

            // 4. Reemplazo en un solo paso.
            AtomicFileReplacement.Replace(temporary, path);

            return written with { Backup = backup, Verification = verification };
        }
        finally
        {
            AtomicFileReplacement.TryDelete(temporary);
        }
    }

    /// <summary>Mensaje de la verificación fallida: nombra qué no coincidió y afirma que el original no se tocó.</summary>
    private static string VerificationFailure(string fileName, WorkbookVerification verification)
    {
        int reported = Math.Min(verification.Failures.Count, OpenXmlWorkbookWriteVerifier.MaximumReportedFailures);
        string detail = string.Join(" ", verification.Failures.Take(reported));
        string rest = verification.Failures.Count > reported
            ? $" Y {verification.Failures.Count - reported} diferencia(s) más."
            : string.Empty;

        return $"No se reemplazó {fileName}: la verificación posterior a la escritura no coincidió con el plan. " +
               $"{detail}{rest} El archivo original quedó como estaba.";
    }

    /// <summary>Copia el original al temporal para trabajar sobre la copia, con el motivo en español si falla.</summary>
    private static void CopyOriginal(string path, string temporary)
    {
        if (!System.IO.File.Exists(path))
        {
            throw new WorkbookWriteException($"El archivo {path} no existe.");
        }

        try
        {
            System.IO.File.Copy(path, temporary, overwrite: false);
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
        {
            throw new WorkbookWriteException(
                $"{System.IO.Path.GetFileName(path)} está abierto en otro programa. " +
                "Hay que cerrarlo y volver a intentar. El archivo original quedó como estaba.",
                exception);
        }
    }

    /// <summary>
    /// El plan se valida antes de tocar nada: sólo se niega a escribir cuando el plan está bloqueado por
    /// columnas faltantes. Un grupo con incongruencia viaja fuera del plan —lo informa
    /// <see cref="PlanillaFillPlan.UntouchedGroups"/>— y no impide escribir los demás (S55).
    /// </summary>
    private static void ValidatePlan(WorkbookSheet target, PlanillaFillPlan plan)
    {
        if (plan.BlockingIssues.Count > 0)
        {
            throw new WorkbookWriteException(
                "Faltan columnas obligatorias: no se escribe nada. " + string.Join(" ", plan.BlockingIssues));
        }

        if (plan.Totals.Count > 0 && target.ColumnOf(OpenXmlWorkbookSheetEditor.CuotaHeader).Length == 0)
        {
            throw new WorkbookWriteException(
                $"La hoja \"{target.SheetName}\" no tiene la columna {OpenXmlWorkbookSheetEditor.CuotaHeader}.");
        }

        foreach (PlanillaFillValue value in plan.Values.Concat(plan.Totals))
        {
            if (target.ColumnOf(value.Header).Length == 0)
            {
                throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene la columna {value.Header}.");
            }
        }

        foreach (PlanillaFillMerge merge in plan.Merges)
        {
            if (target.ColumnOf(merge.Header).Length == 0)
            {
                throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene la columna {merge.Header}.");
            }
        }
    }
}
