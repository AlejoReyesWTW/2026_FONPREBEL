using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// §2.24 (spec 0.25): la comprobación que corre **antes de habilitar el play**. Reusa la sonda de escritura del
/// motor de Excel —la misma que ya decide si la PLANILLA está tomada antes de respaldar y escribir— para los dos
/// insumos, y lee la hoja de la PLANILLA con el lector que ya existe para contar sus celdas llenas.
/// </summary>
/// <remarks>
/// No hay una tercera forma de preguntar si un libro se puede escribir: la sonda es
/// <see cref="WorkbookWriteAvailability"/>, la misma del paso 4 de la fase 1 (§3 y §2.24.2). Un archivo que todavía
/// no existe cuenta como disponible, porque nadie lo tiene tomado.
/// </remarks>
internal sealed class StartReadinessProbe : IStartReadinessProbe
{
    private readonly IWorkbookReader _reader;

    internal StartReadinessProbe(IWorkbookReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;
    }

    /// <inheritdoc />
    public StartReadiness Inspect(StartReadinessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        List<LockedInput> locked = [];

        AddIfLocked(locked, StartInputKind.Base, request.BasePath);
        AddIfLocked(locked, StartInputKind.Planilla, request.PlanillaPath);

        // Con un libro tomado no se lee nada: el aviso que manda es el de cerrarlo, y leer un archivo bloqueado
        // sólo agregaría el error de lectura encima.
        int filled = locked.Count > 0 ? 0 : CountFilledPolicyRows(request.PlanillaPath, request.PlanillaSheet);

        return new StartReadiness(locked, filled);
    }

    private static void AddIfLocked(List<LockedInput> locked, StartInputKind kind, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || WorkbookWriteAvailability.CanOpenForWriting(path))
        {
            return;
        }

        locked.Add(new LockedInput(kind, Path.GetFileName(path.Trim())));
    }

    /// <summary>
    /// Filas de póliza de la PLANILLA que ya traen un importe. Un libro que no se deja leer no habilita ni bloquea
    /// nada acá: el proceso dirá su motivo cuando de verdad lo intente, así que se informa cero.
    /// </summary>
    private int CountFilledPolicyRows(string? planillaPath, string? sheetName)
    {
        if (string.IsNullOrWhiteSpace(planillaPath) || string.IsNullOrWhiteSpace(sheetName))
        {
            return 0;
        }

        try
        {
            return PlanillaPolicyCells.CountFilled(_reader.ReadSheet(planillaPath.Trim(), sheetName.Trim()));
        }
        catch (WorkbookReadException)
        {
            return 0;
        }
    }
}
