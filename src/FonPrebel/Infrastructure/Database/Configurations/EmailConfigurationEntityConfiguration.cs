using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FonPrebel.Infrastructure.Database.Configurations;

/// <summary>
/// Tabla <c>EmailConfiguration</c> según §2.9.3 r4 y r5 (spec 0.31): una fila por cada correo que se haya
/// puesto, con una sola activa a la vez.
/// </summary>
/// <remarks>
/// La unicidad del correo activo la garantiza el índice único filtrado
/// <c>IX_EmailConfiguration_IsActive</c> (<c>WHERE "IsActive" = 1</c>): la base hace cumplir la regla aunque
/// otro camino de código lo intente saltar. La restricción <c>CK_EmailConfiguration_SingleRow</c> se retiró
/// junto con las columnas de servidor, puerto, seguridad y remitente.
/// </remarks>
public sealed class EmailConfigurationEntityConfiguration : IEntityTypeConfiguration<EmailConfiguration>
{
    /// <summary>Nombre del índice único filtrado que admite un solo correo activo.</summary>
    public const string ActiveIndexName = "IX_EmailConfiguration_IsActive";

    /// <summary>Filtro del índice: sólo las filas activas participan de la unicidad.</summary>
    public const string ActiveIndexFilter = "\"IsActive\" = 1";

    public void Configure(EntityTypeBuilder<EmailConfiguration> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("EmailConfiguration");
        builder.HasKey(configuration => configuration.Id);

        // Autoincremento: cada correo nuevo que se guarda deja su propia fila para trazabilidad.
        builder.Property(configuration => configuration.Id).ValueGeneratedOnAdd();

        builder.Property(configuration => configuration.Account);
        builder.Property(configuration => configuration.Cc);
        builder.Property(configuration => configuration.PasswordCipher);
        builder.Property(configuration => configuration.PasswordUpdatedAtUtc);
        builder.Property(configuration => configuration.IsActive).IsRequired();
        builder.Property(configuration => configuration.SessionState)
            .HasConversion(EnumTextConversion.For<EmailSessionState>())
            .HasColumnType("TEXT");
        builder.Property(configuration => configuration.SessionCheckedAtUtc);
        builder.Property(configuration => configuration.UpdatedAtUtc).IsRequired();

        builder.HasIndex(configuration => configuration.IsActive)
            .IsUnique()
            .HasFilter(ActiveIndexFilter)
            .HasDatabaseName(ActiveIndexName);
    }
}
