using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Serilog.Core;
using Serilog.Extensions.Logging;

namespace FonPrebel.Tests.Security;

/// <summary>
/// §2.9.3 y §2.30 r3 (spec 0.31): el login del correo activo se lee descifrado en memoria para el motor de
/// envío (T12) o se informa con un resultado tipado cuando no hay correo activo o el secreto no se descifra en
/// este perfil. La contraseña nunca se registra en la bitácora.
/// </summary>
public sealed class EmailCredentialServiceTests : IDisposable
{
    /// <summary>Valores evidentemente ficticios: ninguna prueba usa una contraseña real.</summary>
    private const string StoredSecret = "contrasena-de-prueba";

    private const string NewSecret = "contrasena-nueva-de-prueba";

    private const string Account = "seguros.fonprebel@ejemplo.test";

    private static readonly DateTime InitialUtc = new(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestDatabase _database = new();
    private readonly DpapiCredentialProvider _provider = new();

    public EmailCredentialServiceTests() => _database.Migrate();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Without_an_active_account_the_login_is_not_configured()
    {
        EmailLoginResult result = await CreateService().ReadActiveLoginAsync();

        Assert.Equal(EmailLoginOutcome.NotConfigured, result.Outcome);
        Assert.False(result.Succeeded);
        Assert.Null(result.Account);
        Assert.Null(result.Password);
    }

    [Fact]
    public async Task An_active_account_with_a_recoverable_secret_returns_the_decrypted_password()
    {
        Seed(Account, StoredSecret);

        EmailLoginResult result = await CreateService().ReadActiveLoginAsync();

        Assert.Equal(EmailLoginOutcome.Ready, result.Outcome);
        Assert.True(result.Succeeded);
        Assert.Equal(Account, result.Account);
        Assert.Equal(StoredSecret, result.Password);
    }

    [Fact]
    public async Task An_active_account_without_a_secret_is_not_configured_and_still_reports_the_account()
    {
        Seed(Account, secret: null);

        EmailLoginResult result = await CreateService().ReadActiveLoginAsync();

        Assert.Equal(EmailLoginOutcome.NotConfigured, result.Outcome);
        Assert.Equal(Account, result.Account);
        Assert.Null(result.Password);
    }

    [Fact]
    public async Task An_undecryptable_secret_is_not_recoverable_and_never_returns_a_password()
    {
        SeedRaw(Account, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        EmailLoginResult result = await CreateService().ReadActiveLoginAsync();

        Assert.Equal(EmailLoginOutcome.NotRecoverable, result.Outcome);
        Assert.Equal(Account, result.Account);
        Assert.Null(result.Password);
    }

    [Fact]
    public async Task An_inactive_row_is_never_used_as_the_active_login()
    {
        using (AppDbContext context = _database.CreateContext())
        {
            context.EmailConfigurations.Add(new EmailConfiguration
            {
                Account = Account,
                PasswordCipher = _provider.Protect(StoredSecret).Value!,
                IsActive = false,
                PasswordUpdatedAtUtc = InitialUtc,
                UpdatedAtUtc = InitialUtc,
            });
            context.SaveChanges();
        }

        EmailLoginResult result = await CreateService().ReadActiveLoginAsync();

        Assert.Equal(EmailLoginOutcome.NotConfigured, result.Outcome);
        Assert.Null(result.Account);
    }

    [Fact]
    public async Task Saving_a_pair_and_reading_the_active_login_returns_the_stored_pair()
    {
        EmailCredentialService service = CreateService();

        Assert.True((await service.SaveAsync(Account, StoredSecret)).Succeeded);

        EmailLoginResult result = await service.ReadActiveLoginAsync();

        Assert.Equal(EmailLoginOutcome.Ready, result.Outcome);
        Assert.Equal(Account, result.Account);
        Assert.Equal(StoredSecret, result.Password);
        Assert.Equal(1, (await service.CountAsync()).Value);
    }

    [Fact]
    public async Task The_password_is_never_stored_in_plain_text_in_the_database_files()
    {
        EmailCredentialService service = CreateService();

        Assert.True((await service.SaveAsync(Account, StoredSecret)).Succeeded);
        Assert.True((await service.SaveAsync(Account, NewSecret)).Succeeded);

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        byte[] databaseBytes = ReadDatabaseDirectoryBytes();

        Assert.False(ContainsText(databaseBytes, StoredSecret));
        Assert.False(ContainsText(databaseBytes, NewSecret));
    }

    [Fact]
    public async Task No_log_line_contains_the_password()
    {
        Seed(Account, StoredSecret);

        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        using (ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddSerilog(logger, dispose: false)))
        {
            EmailCredentialService service = new(
                new EmailSettingsStore(
                    _database.Factory,
                    _provider,
                    factory.CreateLogger<EmailSettingsStore>()),
                _database.Factory,
                _provider,
                factory.CreateLogger<EmailCredentialService>());

            await service.ReadActiveLoginAsync();
            await service.SaveAsync(Account, NewSecret);
            await service.DeleteAsync();
        }

        string executionLog = File.ReadAllText(paths.ExecutionLogPath(today));

        Assert.DoesNotContain(StoredSecret, executionLog, StringComparison.Ordinal);
        Assert.DoesNotContain(NewSecret, executionLog, StringComparison.Ordinal);
        Assert.Contains("correo", executionLog, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_security_registration_resolves_the_provider_and_the_service()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelDatabase(paths);
        services.AddFonPrebelConfiguration();
        services.AddFonPrebelSecurity();

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<DpapiCredentialProvider>(provider.GetRequiredService<ICredentialProvider>());
        Assert.IsType<EmailCredentialService>(provider.GetRequiredService<IEmailCredentialService>());
        Assert.IsType<EmailSettingsStore>(provider.GetRequiredService<IEmailSettingsStore>());
    }

    private EmailCredentialService CreateService(ILogger<EmailCredentialService>? logger = null) =>
        new(
            new EmailSettingsStore(_database.Factory, _provider, NullLogger<EmailSettingsStore>.Instance),
            _database.Factory,
            _provider,
            logger ?? NullLogger<EmailCredentialService>.Instance);

    private void Seed(string account, string? secret) =>
        SeedRaw(account, secret is null ? null : _provider.Protect(secret).Value);

    private void SeedRaw(string account, byte[]? cipher)
    {
        using AppDbContext context = _database.CreateContext();
        context.EmailConfigurations.Add(new EmailConfiguration
        {
            Account = account,
            PasswordCipher = cipher,
            IsActive = true,
            PasswordUpdatedAtUtc = cipher is null ? null : InitialUtc,
            UpdatedAtUtc = InitialUtc,
        });
        context.SaveChanges();
    }

    private byte[] ReadDatabaseDirectoryBytes()
    {
        using MemoryStream buffer = new();
        foreach (string file in Directory.GetFiles(_database.Paths.DatabaseDirectory))
        {
            byte[] content = File.ReadAllBytes(file);
            buffer.Write(content, 0, content.Length);
        }

        return buffer.ToArray();
    }

    private static bool ContainsText(byte[] haystack, string text) =>
        ContainsSequence(haystack, System.Text.Encoding.UTF8.GetBytes(text))
        || ContainsSequence(haystack, System.Text.Encoding.Unicode.GetBytes(text));

    private static bool ContainsSequence(byte[] haystack, byte[] needle)
    {
        for (int start = 0; start <= haystack.Length - needle.Length; start++)
        {
            int offset = 0;
            while (offset < needle.Length && haystack[start + offset] == needle[offset])
            {
                offset++;
            }

            if (offset == needle.Length)
            {
                return true;
            }
        }

        return false;
    }
}
