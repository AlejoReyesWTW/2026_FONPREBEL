using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S184 (T132): el arranque abre una pantalla de bienvenida con el logo y un sonido corto, y recién después
/// muestra la ventana principal. El sonido es un WAV propio del proyecto —validado por su cabecera, sin
/// reproducirlo— y la aplicación deja de abrir la ventana principal de un salto.
/// </summary>
public sealed class SplashStartupTests
{
    private const string SoundRelativePath = "src/Fonprebel/Assets/arranque.wav";
    private const string ProjectRelativePath = "src/Fonprebel/Fonprebel.csproj";
    private const string AppXamlRelativePath = "src/Fonprebel/App.xaml";
    private const string AppCodeRelativePath = "src/Fonprebel/App.xaml.cs";

    /// <summary>Duración máxima del sonido de arranque: un saludo, no una cortina musical.</summary>
    private const double MaximumSoundSeconds = 1.5;

    [Fact]
    public void The_startup_sound_exists_and_is_a_short_valid_wav()
    {
        string path = Path.Combine(Root(), SoundRelativePath);
        Assert.True(File.Exists(path), $"Falta el sonido de arranque: {SoundRelativePath}.");

        byte[] wav = File.ReadAllBytes(path);

        Assert.True(wav.Length > 44, "El WAV de arranque está vacío.");
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));

        WavFormat format = ReadFormat(wav);

        Assert.Equal(1, format.Channels);
        Assert.Equal(44100, format.SampleRate);
        Assert.Equal(16, format.BitsPerSample);
        Assert.InRange(format.Duration.TotalSeconds, 0.3, MaximumSoundSeconds);
    }

    [Fact]
    public void The_startup_sound_is_part_of_the_application_resources()
    {
        string project = File.ReadAllText(Path.Combine(Root(), ProjectRelativePath));

        bool declared =
            project.Contains(@"<Resource Include=""Assets\arranque.wav""", StringComparison.Ordinal) ||
            project.Contains(@"<Content Include=""Assets\arranque.wav""", StringComparison.Ordinal);

        Assert.True(declared, "Fonprebel.csproj no declara Assets\\arranque.wav como Resource ni como Content.");
    }

    [Fact]
    public void The_application_does_not_open_the_main_window_on_its_own()
    {
        string appXaml = File.ReadAllText(Path.Combine(Root(), AppXamlRelativePath));
        string appCode = File.ReadAllText(Path.Combine(Root(), AppCodeRelativePath));

        // Sin StartupUri: el arranque lo conduce App, que primero muestra el splash.
        Assert.DoesNotContain("StartupUri", appXaml, StringComparison.Ordinal);
        Assert.Contains("SplashWindow", appCode, StringComparison.Ordinal);
    }

    private static WavFormat ReadFormat(byte[] wav)
    {
        int offset = 12;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;
        int dataBytes = 0;
        bool hasFormat = false;

        while (offset + 8 <= wav.Length)
        {
            string id = Encoding.ASCII.GetString(wav, offset, 4);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(offset + 4, 4));

            if (id == "fmt ")
            {
                Assert.True(size >= 16, "La cabecera fmt del WAV está incompleta.");

                ushort audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(offset + 8, 2));
                Assert.Equal(1, audioFormat);

                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(offset + 10, 2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(offset + 12, 4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(offset + 22, 2));
                hasFormat = true;
            }
            else if (id == "data")
            {
                dataBytes = size;
            }

            // Cada bloque se alinea a dos bytes; el relleno de un byte no se cuenta como tamaño.
            offset += 8 + size + (size % 2);
        }

        Assert.True(hasFormat, "El WAV no tiene cabecera fmt.");
        Assert.True(dataBytes > 0, "El WAV no tiene datos de audio.");
        Assert.Equal(wav.Length, 44 + dataBytes);

        int blockAlign = channels * (bitsPerSample / 8);
        double seconds = dataBytes / (double)(sampleRate * blockAlign);

        return new WavFormat(channels, sampleRate, bitsPerSample, TimeSpan.FromSeconds(seconds));
    }

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    private sealed record WavFormat(ushort Channels, int SampleRate, ushort BitsPerSample, TimeSpan Duration);
}
