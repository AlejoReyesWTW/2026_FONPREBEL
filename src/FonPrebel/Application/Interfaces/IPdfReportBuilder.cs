namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Una fila del detalle del documento de la fase 3 (§3 de la especificación), tal como la corrida la dejó
/// escrita en la planilla.
/// </summary>
/// <remarks>
/// El PDF no calcula nada por su cuenta: <see cref="CuotaMensual"/> y <see cref="Total"/> son los valores
/// que ya están escritos en el archivo. <see cref="Total"/> es nulo en las filas que la planilla deja sin
/// ese dato porque la celda combinada del grupo lo lleva en otra fila.
/// </remarks>
/// <param name="RiesgoAsegurado">Valor de la columna RIESGO ASEGURADO.</param>
/// <param name="Compania">Valor de la columna COMPAÑÍA.</param>
/// <param name="Concepto">Valor de la columna CONCEPTO.</param>
/// <param name="Poliza">Valor de la columna # PÓLIZA; vacío cuando la fila es un concepto sin póliza.</param>
/// <param name="CuotaMensual">Valor de la columna CUOTA MENSUAL para esa fila.</param>
/// <param name="Total">Valor de la columna TOTAL MENSUAL POLIZA que trae esa fila, si lo trae.</param>
public sealed record PdfReportRow(
    string RiesgoAsegurado,
    string Compania,
    string Concepto,
    string Poliza,
    decimal CuotaMensual,
    decimal? Total);

/// <summary>
/// Un grupo del detalle: las filas que son lo mismo, con el total que la corrida ya escribió para ese grupo.
/// En el documento van juntas en una sola celda combinada de la columna TOTAL (§3).
/// </summary>
/// <param name="Clave">
/// Lo que identifica al grupo: el número de póliza y, cuando la fila no trae póliza, el texto del concepto.
/// </param>
/// <param name="Total">Total del grupo, escrito por la corrida.</param>
/// <param name="Rows">Filas del grupo, en el orden de la planilla.</param>
public sealed record PdfReportGroup(string Clave, decimal Total, IReadOnlyList<PdfReportRow> Rows);

/// <summary>
/// El documento completo de un jubilado (§3, «El documento de la fase 3»).
/// </summary>
/// <param name="PeriodYear">Año del período del lote; es el que va en el título, no uno escrito a mano.</param>
/// <param name="PeriodMonth">Mes del período del lote, de 1 a 12.</param>
/// <param name="Cedula">Cédula del asociado, normalizada sin puntos. Es la contraseña del archivo.</param>
/// <param name="FullName">Nombre del asociado tal como está en la planilla.</param>
/// <param name="Groups">Grupos del detalle, en el orden de la planilla.</param>
public sealed record PdfReportDocument(
    int PeriodYear,
    int PeriodMonth,
    string Cedula,
    string FullName,
    IReadOnlyList<PdfReportGroup> Groups)
{
    /// <summary>Suma de lo que muestra el documento: el importe de la fila <c>TOTALES</c> (§3).</summary>
    public decimal GrandTotal => Groups.Sum(group => group.Total);
}

/// <summary>
/// Genera el PDF de un jubilado con su cifrado aplicado (fase 3, §3 y §2.11).
/// </summary>
/// <remarks>
/// El resultado son los bytes del archivo ya protegido: quien llama sólo tiene que guardarlos en la
/// carpeta de salida. La contraseña de apertura es la cédula del asociado sin puntos (§2.11).
/// </remarks>
public interface IPdfReportBuilder
{
    /// <summary>Genera el PDF del documento indicado y lo devuelve cifrado.</summary>
    byte[] Build(PdfReportDocument document);
}
