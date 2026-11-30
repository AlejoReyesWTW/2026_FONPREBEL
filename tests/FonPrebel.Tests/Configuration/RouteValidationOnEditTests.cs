using System.IO;
using FonPrebel.Application.Validation;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S28 (§2.9.2 r15): al editar un campo de ruta se comprueba en el acto que exista y que se pueda leer o
/// escribir, el propio campo informa que está validando mientras tanto, y una ruta inexistente o sin
/// permiso lo deja inválido con su motivo e impide que el guardado se complete.
/// </summary>
public sealed class RouteValidationOnEditTests
{
    [Fact]
    public async Task An_inexistent_route_ends_invalid_with_its_reason_and_the_save_does_not_persist()
    {
        using ConfigurationTestContext context = new();
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        await context.FillAndSaveAsync();
        int writes = context.WriteCount;

        ValidatedFieldViewModel basePath = context.Settings.Fill.ConsolidadoFile;

        basePath.BeginEditCommand.Execute(null);
        basePath.Value = Path.Combine(context.Database.Paths.Root, "base-inexistente.xlsx");
        await basePath.PendingValidation;

        Assert.False(basePath.IsValid);
        Assert.True(basePath.ShowsError);
        Assert.Contains(FileRouteValidation.ConsolidadoInputParameter, basePath.Message, StringComparison.Ordinal);
        Assert.Contains("no existe un archivo en esa ruta", basePath.Message, StringComparison.Ordinal);

        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved);
        Assert.Equal(writes, context.WriteCount);
        Assert.Equal(
            SettingsViewModel.DescribeBlockers(new[] { basePath }),
            context.Settings.StatusMessage);
    }

    [Fact]
    public async Task A_route_reports_is_validating_while_it_checks_the_path()
    {
        using ConfigurationTestContext context = new();
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();

        ValidatedFieldViewModel outputFolder = context.Settings.Output.Folder;
        bool reportedValidating = false;

        outputFolder.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ValidatedFieldViewModel.IsValidating) && outputFolder.IsValidating)
            {
                reportedValidating = true;
            }
        };

        outputFolder.BeginEditCommand.Execute(null);
        outputFolder.Value = context.OutputFolder;

        Assert.True(outputFolder.IsValidating);
        Assert.True(reportedValidating);

        await outputFolder.PendingValidation;

        Assert.False(outputFolder.IsValidating);
        Assert.True(outputFolder.IsValid);
    }

    [Fact]
    public async Task An_existing_and_accessible_route_ends_valid_and_the_progress_indicator_stops()
    {
        using ConfigurationTestContext context = new();
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();

        ValidatedFieldViewModel outputFolder = context.Settings.Output.Folder;

        outputFolder.BeginEditCommand.Execute(null);
        outputFolder.Value = context.OutputFolder;
        await outputFolder.PendingValidation;

        Assert.True(outputFolder.IsValid);
        Assert.False(outputFolder.IsValidating);
        Assert.True(outputFolder.ShowsSuccess);
        Assert.DoesNotContain(FileRouteValidation.OutputFolderParameter, outputFolder.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_route_that_does_not_exist_ends_invalid_with_its_reason()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel outputFolder = context.Settings.Output.Folder;

        outputFolder.BeginEditCommand.Execute(null);
        outputFolder.Value = Path.Combine(context.Database.Paths.Root, "salida-inexistente");
        await outputFolder.PendingValidation;

        Assert.False(outputFolder.IsValid);
        Assert.Contains(FileRouteValidation.OutputFolderParameter, outputFolder.Message, StringComparison.Ordinal);
        Assert.Contains("no existe una carpeta en esa ruta", outputFolder.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_where_a_file_is_expected_says_so_instead_of_claiming_the_file_is_missing()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel basePath = context.Settings.Fill.ConsolidadoFile;
        basePath.BeginEditCommand.Execute(null);
        basePath.Value = context.Database.Paths.Root;
        await basePath.PendingValidation;

        Assert.False(basePath.IsValid);
        Assert.Contains("esa ruta es una carpeta", basePath.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_where_a_folder_is_expected_says_so_instead_of_claiming_the_folder_is_missing()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        string existingFile = Path.Combine(context.Database.Paths.Root, "salida.xlsx");
        await File.WriteAllTextAsync(existingFile, "x");

        ValidatedFieldViewModel outputFolder = context.Settings.Output.Folder;
        outputFolder.BeginEditCommand.Execute(null);
        outputFolder.Value = existingFile;
        await outputFolder.PendingValidation;

        Assert.False(outputFolder.IsValid);
        Assert.Contains("esa ruta es un archivo", outputFolder.Message, StringComparison.Ordinal);
    }
}
