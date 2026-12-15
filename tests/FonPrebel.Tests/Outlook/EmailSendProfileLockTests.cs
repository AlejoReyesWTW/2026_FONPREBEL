using FonPrebel.Application.Interfaces;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.14 y §2.30 (spec 0.31, S69): la tanda de envío toma el perfil de Edge de Outlook mientras dura entera.
/// Mientras lo tiene tomado, la comprobación de conexión no puede abrir un segundo navegador sobre la misma
/// carpeta y lee el estado que la base ya guarda.
/// </summary>
public sealed class EmailSendProfileLockTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    /// <summary>
    /// El arriendo se toma antes de arrancar la tanda y se suelta al terminar: en mitad del envío nadie más
    /// puede entrar al perfil, y al cerrar la tanda el perfil queda libre otra vez.
    /// </summary>
    [Fact]
    public async Task The_send_batch_holds_the_outlook_profile_while_it_runs()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("8123456", "jubilado@ejemplo.test"));

        TaskCompletionSource<bool> entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        fixture.Browser.SendAsyncHandler = async (_, _) =>
        {
            entered.TrySetResult(true);
            await release.Task.ConfigureAwait(false);

            return OutlookSendResult.Sent;
        };

        Task<EmailSendRunResult> send = fixture.Service.SendBatchAsync(new EmailSendRequest(batchId, "LOTE-S69"));

        await entered.Task;
        Assert.Null(fixture.ProfileLock.TryEnter());

        release.SetResult(true);

        EmailSendRunResult result = await send;

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);

        using IDisposable lease = Assert.IsAssignableFrom<IDisposable>(fixture.ProfileLock.TryEnter());
    }
}
