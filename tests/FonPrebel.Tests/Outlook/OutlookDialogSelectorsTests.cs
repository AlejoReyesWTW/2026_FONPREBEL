using System.Reflection;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S101/T49: la bandeja usa el host actual de Outlook web y los botones OK delante de los diálogos
/// buscan el texto exacto (para no confundir "OK" con otro botón que solo lo contenga).
/// </summary>
public sealed class OutlookDialogSelectorsTests
{
    [Fact]
    public void La_url_de_la_bandeja_es_la_de_outlook_cloud_microsoft()
    {
        Assert.Equal("https://outlook.cloud.microsoft/mail/", PlaywrightOutlookBrowser.OutlookMailUrl);
    }

    [Fact]
    public void Los_botones_ok_de_discard_y_wait_to_send_prefieren_texto_exacto()
    {
        Assert.Equal("button:text-is(\"OK\")", OutlookComposerSelectors.DiscardConfirmButtons[0]);
        Assert.Equal("button:text-is(\"OK\")", OutlookComposerSelectors.WaitToSendOkButtons[0]);
    }

    [Fact]
    public void El_adjunto_termina_de_cargar_con_progreso_visible_y_no_con_indicadores_ocultos()
    {
        FieldInfo field = typeof(PlaywrightOutlookBrowser).GetField(
            "AttachmentReadyScript",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("No existe el script AttachmentReadyScript.");
        string script = (string)field.GetValue(null)!;

        Assert.Contains("if (isVisible(item)) return true;", script, StringComparison.Ordinal);
    }
}
