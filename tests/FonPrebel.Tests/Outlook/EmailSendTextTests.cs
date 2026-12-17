using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S79/T27: el asunto y el cuerpo del correo son los del analista; el mes y el año salen de la pestaña de la
/// PLANILLA que se procesa (o, si no hay mes reconocible, del momento del envío) y el nombre del jubilado va en
/// mayúsculas en el asunto.
/// </summary>
public sealed class EmailSendTextTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0);

    [Theory]
    [InlineData("NOVIEMBRE", "NOVIEMBRE", 2026)]
    [InlineData("octubre 2025", "OCTUBRE", 2025)]
    [InlineData("PLANILLA DICIEMBRE 2026", "DICIEMBRE", 2026)]
    [InlineData("SEPTIEMBRE", "SEPTIEMBRE", 2026)]
    public void Month_and_year_come_from_the_planilla_sheet(string sheet, string month, int year)
    {
        EmailSendPeriod period = EmailSendText.PeriodFromSheet(sheet, Now);

        Assert.Equal(month, period.MonthName);
        Assert.Equal(year, period.Year);
    }

    [Fact]
    public void Without_a_sheet_month_the_month_of_the_send_is_used()
    {
        EmailSendPeriod period = EmailSendText.PeriodFromSheet(null, Now);

        Assert.Equal("DICIEMBRE", period.MonthName);
        Assert.Equal(2026, period.Year);

        EmailSendPeriod other = EmailSendText.PeriodFromSheet("Hoja1", new DateTime(2027, 3, 1));

        Assert.Equal("MARZO", other.MonthName);
        Assert.Equal(2027, other.Year);
    }

    [Fact]
    public void Subject_carries_month_year_and_the_jubilado_name_in_upper_case()
    {
        Assert.Equal(
            "Cuenta de cobro NOVIEMBRE AÑO 2026_BETANCUR ESCOBAR LUIS HERNAN",
            EmailSendText.Subject(new EmailSendPeriod("NOVIEMBRE", 2026), " Betancur Escobar Luis Hernan "));
    }

    [Fact]
    public void Body_is_the_analyst_text_with_the_period_month_and_year_in_paragraphs()
    {
        string body = EmailSendText.Body(new EmailSendPeriod("NOVIEMBRE", 2026));
        string[] paragraphs = body.Split("\n\n");

        Assert.Equal(
            new[]
            {
                "Cordial saludo",
                "Estimado Afiliad@",
                "Adjunto encontrará la cuenta de cobro correspondiente al mes de NOVIEMBRE de 2026 con relación " +
                "a los compromisos adquiridos con FONPREBEL.",
                "La contraseña del documento es su documento de Identidad sin puntos ni comas.",
                "Nota: Importante realizar la consignación a la cuenta corriente número 016-924-379-06, el soporte " +
                "de pago debe ser enviado al correo: lina.cardona@prebel.com.co",
                "Agradecemos abstenerse de efectuar el pago hasta recibir la correspondiente cuenta de cobro",
                "Cualquier duda e inquietud con gusto será atendida.",
                "Cordialmente;",
            },
            paragraphs);

        Assert.Equal(
            "Cordial saludo Estimado Afiliad@ Adjunto encontrará la cuenta de cobro correspondiente al mes de " +
            "NOVIEMBRE de 2026 con relación a los compromisos adquiridos con FONPREBEL. La contraseña del " +
            "documento es su documento de Identidad sin puntos ni comas. Nota: Importante realizar la " +
            "consignación a la cuenta corriente número 016-924-379-06, el soporte de pago debe ser enviado al " +
            "correo: lina.cardona@prebel.com.co Agradecemos abstenerse de efectuar el pago hasta recibir la " +
            "correspondiente cuenta de cobro Cualquier duda e inquietud con gusto será atendida. Cordialmente;",
            string.Join(' ', paragraphs));
    }
}
