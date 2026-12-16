using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r16 (spec 0.33, S73): la pantalla «Selección de la cuenta» de Microsoft. Lo que se puede probar sin
/// abrir Edge vive en <see cref="OutlookAccountChooser"/>: el texto de la opción «Usar otra cuenta» en español
/// y en inglés, la decisión de pulsarla o de fallar cuando no está y los selectores del flujo de Microsoft.
/// El clic real en la ventana de Edge queda para la validación manual del analista.
/// </summary>
public sealed class OutlookAccountChooserTests
{
    [Theory]
    [InlineData("Usar otra cuenta")]
    [InlineData("usar otra cuenta")]
    [InlineData("USAR OTRA CUENTA")]
    [InlineData("  Usar   otra   cuenta  ")]
    [InlineData("Usar otra cuenta.")]
    [InlineData("Usar\u00A0otra\u00A0cuenta")]
    [InlineData("Use another account")]
    [InlineData("use another account")]
    [InlineData("USE ANOTHER ACCOUNT")]
    public void The_other_account_option_is_recognised_in_Spanish_and_English_whatever_the_case(string visibleText)
    {
        Assert.True(OutlookAccountChooser.IsOtherAccountOption(visibleText));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("seguros.fonprebel@ejemplo.test")]
    [InlineData("Cuenta de trabajo o escuela")]
    [InlineData("Work or school account")]
    [InlineData("Selección de la cuenta")]
    [InlineData("Pick an account")]
    [InlineData("Elige una cuenta")]
    [InlineData("Obtener una cuenta nueva")]
    [InlineData("Create a new account")]
    public void A_known_account_tile_or_the_chooser_title_is_never_taken_for_the_other_account_option(
        string? visibleText)
    {
        Assert.False(OutlookAccountChooser.IsOtherAccountOption(visibleText));
    }

    [Fact]
    public void The_selectors_use_the_stable_id_and_the_Spanish_and_English_texts_case_insensitively()
    {
        Assert.Contains("#otherTile", OutlookAccountChooser.OtherAccountSelectors);
        Assert.Contains(
            OutlookAccountChooser.OtherAccountSelectors,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("usar otra cuenta", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookAccountChooser.OtherAccountSelectors,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("use another account", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));

        // Un azulejo de una cuenta ya conocida nunca se pulsa.
        Assert.DoesNotContain(
            OutlookAccountChooser.OtherAccountSelectors,
            selector => selector.StartsWith("#tile_", StringComparison.Ordinal));
        Assert.DoesNotContain(
            OutlookAccountChooser.OtherAccountSelectors,
            selector => selector.Contains("@", StringComparison.Ordinal));
    }

    [Fact]
    public void The_chooser_page_is_recognised_without_any_account_or_password_field()
    {
        Assert.Contains("#tilesHolder", OutlookAccountChooser.PageSelectors);
        Assert.Contains(
            OutlookAccountChooser.PageSelectors,
            selector => selector.Contains("Selección de la cuenta", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            OutlookAccountChooser.PageSelectors,
            selector => selector.Contains("Pick an account", StringComparison.OrdinalIgnoreCase));

        // La pantalla de selección no trae campo de correo ni de contraseña en sus marcadores.
        Assert.DoesNotContain(
            OutlookAccountChooser.PageSelectors,
            selector => selector.Contains("i0116", StringComparison.Ordinal));
        Assert.DoesNotContain(
            OutlookAccountChooser.PageSelectors,
            selector => selector.Contains("i0118", StringComparison.Ordinal));
    }

    [Fact]
    public void On_the_chooser_page_the_other_account_option_is_clicked()
    {
        Assert.Equal(
            AccountChooserAction.ClickOtherAccount,
            OutlookAccountChooser.Decide(isChooserPage: true, offersOtherAccount: true));
    }

    [Fact]
    public void A_chooser_page_that_does_not_offer_the_other_account_option_fails_the_attempt()
    {
        Assert.Equal(
            AccountChooserAction.RejectAttempt,
            OutlookAccountChooser.Decide(isChooserPage: true, offersOtherAccount: false));
    }

    [Fact]
    public void A_normal_login_page_keeps_the_sign_in_flow_unchanged()
    {
        Assert.Equal(
            AccountChooserAction.ContinueSignIn,
            OutlookAccountChooser.Decide(isChooserPage: false, offersOtherAccount: false));
    }

    [Fact]
    public void The_other_account_option_is_clicked_even_when_the_page_title_did_not_match()
    {
        Assert.Equal(
            AccountChooserAction.ClickOtherAccount,
            OutlookAccountChooser.Decide(isChooserPage: false, offersOtherAccount: true));
    }
}
