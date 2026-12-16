using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r4 y r16 (spec 0.33, S74): la pantalla real de verificación de Microsoft («Compruebe su identidad»,
/// <c>login.microsoftonline.com/common/resume</c>) y el paso «¿Mantener la sesión iniciada?» / «Stay signed in?».
/// Lo que se puede probar sin abrir Edge vive en <see cref="OutlookScreenMarkers"/>: los marcadores en español
/// y en inglés, la clasificación de la pantalla y la decisión de pulsar «Sí» sólo en la página de mantener la
/// sesión. El clic real en la ventana de Edge queda para la validación manual del analista.
/// </summary>
public sealed class OutlookTwoFactorScreenTests
{
    [Theory]
    [InlineData("Compruebe su identidad")]
    [InlineData("Su organización requiere métodos de inicio de sesión adicionales para obtener acceso a este recurso.")]
    [InlineData("Aprobar una solicitud en la aplicación Microsoft Authenticator")]
    [InlineData("Usar un código de verificación")]
    [InlineData("Cara, huella digital, PIN o clave de seguridad")]
    [InlineData("Verify your identity")]
    [InlineData("Your organization requires additional sign-in methods to access this resource.")]
    [InlineData("Approve a request in the Microsoft Authenticator app")]
    [InlineData("Use a verification code")]
    [InlineData("Face, fingerprint, PIN or security key")]
    [InlineData("Escriba el código")]
    [InlineData("Enter code")]
    [InlineData("Apruebe la solicitud")]
    [InlineData("Approve sign in")]
    public void The_real_verification_page_and_its_English_equivalent_are_recognised_as_two_factor(string text)
    {
        Assert.True(OutlookScreenMarkers.IsTwoFactorText(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Iniciar sesión")]
    [InlineData("Sign in")]
    [InlineData("Escriba su correo electrónico")]
    [InlineData("Bandeja de entrada")]
    [InlineData("Inbox")]
    [InlineData("¿Mantener la sesión iniciada?")]
    [InlineData("Stay signed in?")]
    [InlineData("Cancelar")]
    public void A_login_mailbox_or_keep_signed_in_text_is_not_taken_for_the_two_factor_page(string? text)
    {
        Assert.False(OutlookScreenMarkers.IsTwoFactorText(text));
    }

    [Fact]
    public void The_two_factor_markers_keep_the_existing_ids_and_add_the_spanish_and_english_texts()
    {
        string joined = string.Join('\n', OutlookScreenMarkers.TwoFactorMarkers);

        // Los marcadores que ya existían siguen ahí.
        Assert.Contains("#idTxtBx_SAOTCC_OTC", joined, StringComparison.Ordinal);
        Assert.Contains("#idDiv_SAOTCC_Description", joined, StringComparison.Ordinal);
        Assert.Contains("#idDiv_SAOTCAS_Description", joined, StringComparison.Ordinal);
        Assert.Contains("input[name=\"otc\"]", joined, StringComparison.Ordinal);
        Assert.Contains("input[autocomplete=\"one-time-code\"]", joined, StringComparison.Ordinal);
        Assert.Contains("Escriba el código", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Enter code", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Verify your identity", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Compruebe su identidad", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Apruebe la solicitud", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Approve sign in", joined, StringComparison.OrdinalIgnoreCase);

        // La página real de la foto y su equivalente en inglés también se reconocen.
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Su organización requiere métodos de inicio de sesión adicionales", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Aprobar una solicitud en la aplicación", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Usar un código de verificación", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Cara, huella digital, PIN o clave de seguridad", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Your organization requires additional sign-in methods", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Approve a request", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Use a verification code", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
        Assert.Contains(
            OutlookScreenMarkers.TwoFactorMarkers,
            selector => selector.StartsWith("text=/", StringComparison.Ordinal)
                && selector.Contains("Face, fingerprint, PIN or security key", StringComparison.OrdinalIgnoreCase)
                && selector.EndsWith("/i", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("¿Mantener la sesión iniciada?")]
    [InlineData("Mantener la sesión iniciada")]
    [InlineData("Stay signed in?")]
    [InlineData("  stay   signed   in  ")]
    public void The_keep_signed_in_page_is_recognised_in_spanish_and_english(string text)
    {
        Assert.True(OutlookScreenMarkers.IsKeepSignedInText(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Compruebe su identidad")]
    [InlineData("Verify your identity")]
    [InlineData("Iniciar sesión")]
    [InlineData("Bandeja de entrada")]
    public void A_login_or_two_factor_text_is_not_taken_for_the_keep_signed_in_page(string? text)
    {
        Assert.False(OutlookScreenMarkers.IsKeepSignedInText(text));
    }

    [Fact]
    public void The_keep_signed_in_page_is_detected_by_its_checkbox_and_its_spanish_and_english_title()
    {
        string joined = string.Join('\n', OutlookScreenMarkers.KeepSignedInMarkers);

        Assert.Contains("#KmsiCheckboxField", joined, StringComparison.Ordinal);
        Assert.Contains("Mantener la sesión iniciada", joined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Stay signed in", joined, StringComparison.OrdinalIgnoreCase);
        Assert.All(OutlookScreenMarkers.KeepSignedInMarkers, selector => Assert.DoesNotContain("i0118", selector, StringComparison.Ordinal));
    }

    [Fact]
    public void The_keep_signed_in_confirmation_uses_the_primary_yes_button()
    {
        Assert.Contains("#idSIButton9", OutlookScreenMarkers.KeepSignedInButtons);
        Assert.Contains(
            OutlookScreenMarkers.KeepSignedInButtons,
            selector => selector.Contains("Sí", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            OutlookScreenMarkers.KeepSignedInButtons,
            selector => selector.Contains("Yes", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Only_the_keep_signed_in_page_presses_yes()
    {
        Assert.Equal(
            KeepSignedInAction.Accept,
            OutlookScreenMarkers.DecideKeepSignedIn(isKeepSignedInPage: true, offersYesButton: true));

        // La página de ingreso o la de verificación nunca pulsan «Sí», aunque el botón exista.
        Assert.Equal(
            KeepSignedInAction.None,
            OutlookScreenMarkers.DecideKeepSignedIn(isKeepSignedInPage: false, offersYesButton: true));
        Assert.Equal(
            KeepSignedInAction.None,
            OutlookScreenMarkers.DecideKeepSignedIn(isKeepSignedInPage: false, offersYesButton: false));

        // Si la página es la de mantener la sesión pero el botón no está, se sigue esperando sin pulsar nada.
        Assert.Equal(
            KeepSignedInAction.None,
            OutlookScreenMarkers.DecideKeepSignedIn(isKeepSignedInPage: true, offersYesButton: false));
    }

    [Fact]
    public void The_verification_page_is_classified_as_TwoFactorRequired_and_wins_over_the_other_screens()
    {
        Assert.Equal(
            OutlookBrowserGate.TwoFactorRequired,
            OutlookScreenMarkers.ClassifyScreen(twoFactor: true, login: false, mailbox: false));
        Assert.Equal(
            OutlookBrowserGate.TwoFactorRequired,
            OutlookScreenMarkers.ClassifyScreen(twoFactor: true, login: true, mailbox: true));
        Assert.Equal(
            OutlookBrowserGate.LoginRequired,
            OutlookScreenMarkers.ClassifyScreen(twoFactor: false, login: true, mailbox: false));
        Assert.Equal(
            OutlookBrowserGate.SessionActive,
            OutlookScreenMarkers.ClassifyScreen(twoFactor: false, login: false, mailbox: true));
        Assert.Equal(
            OutlookBrowserGate.Unknown,
            OutlookScreenMarkers.ClassifyScreen(twoFactor: false, login: false, mailbox: false));
    }
}
