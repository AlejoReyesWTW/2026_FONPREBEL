using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S172 (T119): el interruptor «Verificar la conexión automáticamente» de la tarjeta «Intervalos y
/// concurrencia» (el analista pidió que la verificación «la configuren en la sección de configuración»).
/// Encendido por omisión; apagado, la comprobación automática no ocurre y quedan la manual y la del envío.
/// El interruptor entra por el mismo camino de siempre de Configuración: carga, guardado, seguimiento de
/// cambios del botón Guardar (§2.9.2 r10-r11) y cancelación (r13).
/// </summary>
public sealed class IntervalsAutoCheckSwitchTests
{
    private const string Key = "Connections.AutoCheckEnabled";

    [Fact]
    public async Task S172_sin_valor_guardado_el_interruptor_queda_encendido_por_omision()
    {
        using ConfigurationTestContext context = new();

        await context.Settings.Intervals.LoadAsync();

        Assert.True(context.Settings.Intervals.IsAutoCheckEnabled);
    }

    [Fact]
    public async Task S172_el_interruptor_guarda_su_valor_y_lo_vuelve_a_leer()
    {
        using ConfigurationTestContext context = new();
        await context.Settings.LoadAsync();

        context.Settings.Intervals.IsAutoCheckEnabled = false;
        ConfigurationWriteResult saved = await context.Settings.Intervals.SaveAsync();

        Assert.True(saved.Succeeded);
        Assert.Equal("false", await ReadStoredAsync(context));

        await context.Settings.Intervals.LoadAsync();
        Assert.False(context.Settings.Intervals.IsAutoCheckEnabled);
    }

    [Fact]
    public async Task S172_el_interruptor_participa_en_el_seguimiento_de_cambios_del_guardado()
    {
        using ConfigurationTestContext context = new();
        await context.ConfigurationStore.EnsureDefaultsAsync();
        await context.Settings.LoadAsync();

        Assert.False(context.Settings.HasChanges);

        context.Settings.Intervals.IsAutoCheckEnabled = false;
        Assert.True(context.Settings.HasChanges);
        Assert.True(context.Settings.CanSave);

        // Volver al valor guardado deja de haber cambio que guardar.
        context.Settings.Intervals.IsAutoCheckEnabled = true;
        Assert.False(context.Settings.HasChanges);
    }

    [Fact]
    public async Task S172_cancelar_devuelve_el_interruptor_al_valor_guardado()
    {
        using ConfigurationTestContext context = new();
        await context.ConfigurationStore.EnsureDefaultsAsync();
        await context.Settings.LoadAsync();

        context.Settings.Intervals.IsAutoCheckEnabled = false;
        await context.Settings.CancelAsync();

        Assert.True(context.Settings.Intervals.IsAutoCheckEnabled);
        Assert.Equal("true", await ReadStoredAsync(context));
    }

    private static async Task<string?> ReadStoredAsync(ConfigurationTestContext context)
    {
        ConfigurationReadResult<string> read = await context.ConfigurationStore.ReadTextAsync(Key);

        return read.Succeeded ? read.Value : null;
    }
}
