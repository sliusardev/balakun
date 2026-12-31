using System.IO;
using NAudio;
using NAudio.Wave;

namespace Balakun;

/// <summary>Відтворення звуку. Не залежить від програвача Windows, якого в деяких її випусках немає.</summary>
public sealed class Player
{
    WaveStream? reader;
    IWavePlayer? output;

    /// <summary>Тести підставляють сюди беззвучний пристрій.</summary>
    internal static Func<IWavePlayer> NewOutput = () => new WaveOutEvent { DesiredLatency = 200 };

    /// <summary>Запис дограв до кінця. Після зупинки чи паузи не викликається.</summary>
    public event Action? Ended;

    public bool IsPlaying => output?.PlaybackState == PlaybackState.Playing;
    public TimeSpan Duration => reader?.TotalTime ?? default;

    public TimeSpan Position
    {
        get => reader?.CurrentTime ?? default;
        set { if (reader is not null) reader.CurrentTime = value < default(TimeSpan) ? default : value > Duration ? Duration : value; }
    }

    public void Open(string path)
    {
        Close();
        reader = Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase) ? new WaveFileReader(path) : new MediaFoundationReader(path);
    }

    public void Play()
    {
        if (reader is null) return;
        try
        {
            if (output is null)
            {
                output = NewOutput();
                output.PlaybackStopped += (sender, _) =>
                {
                    if (sender != output) return;  // зупинили самі
                    Stop();
                    Ended?.Invoke();
                };
                output.Init(reader);
            }
            output.Play();
        }
        catch (MmException)
        {
            Stop();
            throw new IOException("Не вдалося відтворити звук. Перевірте, чи під'єднано навушники або колонки.");
        }
    }

    public void Pause() => output?.Pause();

    public void Stop()
    {
        var old = output;
        output = null;
        old?.Dispose();
        Position = default;
    }

    public void Close()
    {
        Stop();
        reader?.Dispose();
        reader = null;
    }
}
