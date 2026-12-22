using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// S154: la comprobación por <b>contenido</b> de la tarjeta «Lectura de la BASE y completado de la PLANILLA DE
/// COBROS». Que la ruta exista no dice qué libro es: el analista puede dejar la planilla en el Consolidado 1 y el
/// Excel anual en el Consolidado 2, o apuntar los dos al Excel anual. Acá se reconoce cada hoja por lo que trae
/// adentro y el veredicto se publica en el campo que corresponde.
/// </summary>
/// <remarks>
/// <para>
/// El veredicto se calcula en dos momentos, con el mismo código: dentro de la validación de cada ruta —así el
/// guardado, que revalida antes de decidir, lo espera— y al cambiar alguna de las dos hojas.
/// </para>
/// <para>
/// Lo que no se pudo leer no bloquea ni se inventa: se avisa en <see cref="ContentCheckMessage"/>, sin la marca
/// roja del campo, porque una hoja que no se deja leer no prueba que el analista se equivocó.
/// </para>
/// </remarks>
public sealed partial class FillSettingsViewModel
{
    /// <summary>S154: aviso sin bloqueo de lo que no se pudo comprobar por contenido.</summary>
    [ObservableProperty]
    private string _contentCheckMessage = string.Empty;

    /// <summary>Último veredicto que dejó la validación de cada ruta; se publica al completarse, en la pantalla.</summary>
    private RolesFinding _rolesFromConsolidado = RolesFinding.None;

    private RolesFinding _rolesFromPlanilla = RolesFinding.None;

    private Task _pendingContentCheck = Task.CompletedTask;

    /// <summary>S154: última comprobación por contenido disparada por un cambio de hoja.</summary>
    public Task PendingContentCheck => _pendingContentCheck;

    /// <summary>S154: hay una nota de lo que no se pudo comprobar por contenido.</summary>
    public bool HasContentCheckMessage => ContentCheckMessage.Length > 0;

    partial void OnContentCheckMessageChanged(string value) => OnPropertyChanged(nameof(HasContentCheckMessage));

    /// <summary>
    /// S154: valida la ruta como siempre y, si la ruta sirve, comprueba además que ese libro sea el que le toca a
    /// este campo. El veredicto se guarda para publicarlo al completarse la validación.
    /// </summary>
    private ValidationResult ValidateRoute(string? path, bool isBase)
    {
        ValidationResult route = isBase
            ? FileRouteValidation.ValidateConsolidadoInput(path)
            : FileRouteValidation.ValidatePlanillaInput(path);

        RolesFinding finding = route.IsValid ? RunRolesCheck() : RolesFinding.None;

        if (isBase)
        {
            _rolesFromConsolidado = finding;
        }
        else
        {
            _rolesFromPlanilla = finding;
        }

        return route;
    }

    /// <summary>S154: cambiar la hoja cambia qué libro es cada uno, así que se vuelve a comprobar el contenido.</summary>
    private void ScheduleContentCheck() => _pendingContentCheck = RunContentCheckAsync();

    /// <summary>La comprobación por contenido que no viene de la validación de una ruta: lee y publica.</summary>
    private async Task RunContentCheckAsync()
    {
        RolesFinding finding = await Task.Run(RunRolesCheck).ConfigureAwait(true);

        ApplyRoles(finding);
    }

    /// <summary>Publica el veredicto en los dos campos y en la nota de la tarjeta, en un solo paso.</summary>
    private void ApplyRoles(RolesFinding finding)
    {
        ConsolidadoFile.ContentError = finding.ConsolidadoError;
        PlanillaFile.ContentError = finding.PlanillaError;
        ContentCheckMessage = finding.Note;
    }

    /// <summary>
    /// S154: qué libro es cada uno según el contenido de las dos hojas. Sin las dos rutas y las dos hojas elegidas
    /// no hay nada que comparar: el aviso de la tarjeta ya pide completarlas.
    /// </summary>
    private RolesFinding RunRolesCheck()
    {
        string basePath = ConsolidadoFile.Value.Trim();
        string baseSheet = (ConsolidatedSheet ?? string.Empty).Trim();
        string planillaPath = PlanillaFile.Value.Trim();
        string planillaSheet = (PlanillaSheet ?? string.Empty).Trim();

        if (basePath.Length == 0 || baseSheet.Length == 0 || planillaPath.Length == 0 || planillaSheet.Length == 0)
        {
            return RolesFinding.None;
        }

        InputRolesCheck check = InputSheetRoles.Inspect(_reader, basePath, baseSheet, planillaPath, planillaSheet);
        string baseFile = Path.GetFileName(basePath);
        string planillaFile = Path.GetFileName(planillaPath);

        if (check.Verdict != InputRolesVerdict.Unverified && check.Verdict != InputRolesVerdict.Correct)
        {
            return RolesFor(check.Verdict, baseFile, baseSheet, planillaFile, planillaSheet);
        }

        // S156: dos hojas de meses distintos bloquean el guardado y la ejecución; se dice en los dos campos.
        if (check.Months?.Verdict == SheetMonthVerdict.Different)
        {
            string months = InputRolesNotices.MonthsDifferField(baseFile, baseSheet, planillaFile, planillaSheet);

            return new(months, months, string.Empty);
        }

        if (check.Verdict == InputRolesVerdict.Unverified)
        {
            return Unverified(check, basePath, baseSheet, planillaPath, planillaSheet);
        }

        // S156: un nombre de hoja que no dice el mes no bloquea: se avisa en la tarjeta sin marca roja.
        return check.Months?.Verdict == SheetMonthVerdict.Unverified
            ? new(
                string.Empty,
                string.Empty,
                InputRolesNotices.MonthsUnverifiedNote(baseFile, baseSheet, planillaFile, planillaSheet))
            : RolesFinding.None;
    }

    /// <summary>S154: los hallazgos de contenido que sí bloquean el campo donde se muestran.</summary>
    private static RolesFinding RolesFor(
        InputRolesVerdict verdict,
        string baseFile,
        string baseSheet,
        string planillaFile,
        string planillaSheet) =>
        verdict switch
        {
            InputRolesVerdict.Swapped => new(
                InputRolesNotices.Swapped,
                InputRolesNotices.Swapped,
                string.Empty),
            InputRolesVerdict.PlanillaAsConsolidated1 => new(
                InputRolesNotices.PlanillaAsConsolidated1(baseFile, baseSheet),
                string.Empty,
                string.Empty),
            InputRolesVerdict.BaseAsConsolidated2 => new(
                string.Empty,
                InputRolesNotices.BaseAsConsolidated2(planillaFile, planillaSheet),
                string.Empty),
            InputRolesVerdict.BaseWithoutAmounts => new(
                InputRolesNotices.BaseWithoutAmounts(baseFile, baseSheet),
                string.Empty,
                string.Empty),
            _ => RolesFinding.None,
        };

    /// <summary>
    /// S154: lo que no se pudo comprobar se avisa sin bloquear. Una ruta sin archivo no entra acá: ese campo ya lo
    /// dice con su propio motivo y no hace falta repetirlo.
    /// </summary>
    private static RolesFinding Unverified(
        InputRolesCheck check,
        string basePath,
        string baseSheet,
        string planillaPath,
        string planillaSheet)
    {
        if (!File.Exists(basePath) || !File.Exists(planillaPath))
        {
            return RolesFinding.None;
        }

        string note = check.Consolidated1 is null || !check.Consolidated1.HasBaseColumns
            ? InputRolesNotices.UnverifiedBase(Path.GetFileName(basePath), baseSheet)
            : InputRolesNotices.UnverifiedPlanilla(Path.GetFileName(planillaPath), planillaSheet);

        return new(string.Empty, string.Empty, note);
    }

    /// <summary>S154: lo que la comprobación deja en cada campo —vacío cuando no hay hallazgo— y su nota.</summary>
    private sealed record RolesFinding(string ConsolidadoError, string PlanillaError, string Note)
    {
        internal static RolesFinding None { get; } = new(string.Empty, string.Empty, string.Empty);
    }
}
