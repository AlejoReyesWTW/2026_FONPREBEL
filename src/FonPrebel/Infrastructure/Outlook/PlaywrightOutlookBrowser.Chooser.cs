using System.Text.RegularExpressions;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r16 (spec 0.33, S73): qué hacer cuando la pantalla de ingreso de Microsoft es la «Selección de la
/// cuenta», la que ofrece las cuentas ya conocidas por Windows o Edge y la opción «Usar otra cuenta», sin
/// campo de correo ni de contraseña.
/// </summary>
public enum AccountChooserAction
{
    /// <summary>La pantalla no es la selección de cuenta: el ingreso sigue como siempre.</summary>
    ContinueSignIn = 0,

    /// <summary>La página ofrece «Usar otra cuenta»: se pulsa esa opción y sigue el ingreso normal.</summary>
    ClickOtherAccount = 1,

    /// <summary>Es la selección de cuenta y no ofrece «Usar otra cuenta»: el intento falla con su motivo.</summary>
    RejectAttempt = 2,
}

/// <summary>
/// §2.30 r16: la lógica de la «Selección de la cuenta» que se puede probar sin abrir Edge. Los selectores
/// siguen el orden del flujo de Microsoft —primero los identificadores estables y después los textos visibles
/// en español y en inglés—, y un azulejo de una cuenta ya conocida nunca se confunde con «Usar otra cuenta».
/// </summary>
public static class OutlookAccountChooser
{
    /// <summary>Textos de la opción en español y en inglés (§2.30 r16).</summary>
    public static readonly string[] OtherAccountPhrases =
    [
        "Usar otra cuenta",
        "Use another account",
    ];

    /// <summary>
    /// Selectores de la opción «Usar otra cuenta»: el id estable de Microsoft (<c>#otherTile</c>) y, si no
    /// está, sus textos visibles sin importar mayúsculas. Nunca apuntan a un azulejo de cuenta conocida.
    /// </summary>
    public static readonly string[] OtherAccountSelectors =
    [
        "#otherTile",
        "#otherTileText",
        .. OtherAccountPhrases.Select(phrase => $"text=/{phrase}/i"),
    ];

    /// <summary>
    /// Selectores que delatan la pantalla de selección de cuenta: su contenedor de azulejos y los títulos en
    /// español y en inglés. Ninguno es un campo de correo ni de contraseña.
    /// </summary>
    public static readonly string[] PageSelectors =
    [
        "#tilesHolder",
        "#otherTile",
        "text=/Selección de la cuenta/i",
        "text=/Elige una cuenta/i",
        "text=/Pick an account/i",
        "text=/Choose an account/i",
    ];

    /// <summary>
    /// Dice si un texto visible es la opción «Usar otra cuenta» / «Use another account», sin importar
    /// mayúsculas, espacios sobrantes ni puntuación final. Un correo o el nombre de una cuenta ya conocida
    /// nunca coincide.
    /// </summary>
    public static bool IsOtherAccountOption(string? visibleText)
    {
        string text = Normalize(visibleText);

        return text.Length > 0
            && OtherAccountPhrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// §2.30 r16: decide qué hacer con la pantalla. Si la página ofrece «Usar otra cuenta» se pulsa; si es la
    /// selección de cuenta y no la ofrece, el intento falla con su motivo; si no es la selección, el ingreso
    /// sigue como siempre.
    /// </summary>
    public static AccountChooserAction Decide(bool isChooserPage, bool offersOtherAccount)
    {
        if (offersOtherAccount)
        {
            return AccountChooserAction.ClickOtherAccount;
        }

        return isChooserPage ? AccountChooserAction.RejectAttempt : AccountChooserAction.ContinueSignIn;
    }

    /// <summary>Normaliza el texto visible: junta los espacios de más y quita la puntuación final.</summary>
    public static string Normalize(string? visibleText)
    {
        if (string.IsNullOrWhiteSpace(visibleText))
        {
            return string.Empty;
        }

        return Regex.Replace(visibleText, @"\s+", " ").Trim().TrimEnd('.', ':', '…', '>', '›').Trim();
    }
}

public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>
    /// §2.30 r16: si la pantalla es la «Selección de la cuenta», pulsa «Usar otra cuenta» y espera el campo de
    /// la cuenta para que el ingreso siga su camino normal. Devuelve falso cuando es la selección de cuenta y
    /// no ofrece la opción, o cuando después de pulsarla no aparece el campo: el intento falla como hoy.
    /// </summary>
    private async Task<bool> TryLeaveAccountChooserAsync(CancellationToken cancellationToken)
    {
        bool isChooserPage = await AnyVisibleAsync(OutlookAccountChooser.PageSelectors).ConfigureAwait(false);
        bool offersOtherAccount = await AnyVisibleAsync(OutlookAccountChooser.OtherAccountSelectors).ConfigureAwait(false);

        switch (OutlookAccountChooser.Decide(isChooserPage, offersOtherAccount))
        {
            case AccountChooserAction.ContinueSignIn:
                return true;

            case AccountChooserAction.RejectAttempt:
                return false;

            default:
                if (!await ClickFirstVisibleAsync(OutlookAccountChooser.OtherAccountSelectors).ConfigureAwait(false))
                {
                    return false;
                }

                return await WaitForAnyVisibleAsync(AccountFields, cancellationToken).ConfigureAwait(false);
        }
    }
}
