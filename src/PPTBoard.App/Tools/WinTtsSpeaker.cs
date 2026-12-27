using System.Runtime.InteropServices;
using PPTBoard.App.Host;

namespace PPTBoard.App.Tools;

/// <summary>
/// Lightweight Windows SAPI (WinTTS) wrapper with instant interruption of previous speech.
/// Uses late-bound COM SAPI.SpVoice so zero external packages are required on Windows 10.
/// </summary>
public sealed class WinTtsSpeaker : IDisposable
{
    private const int SVSFlagsAsync = 1;
    private const int SVSFPurgeBeforeSpeak = 2;

    private readonly object _gate = new();
    private dynamic? _voice;
    private bool _initAttempted;
    private bool _disposed;

    public bool SuppressForTest { get; set; }

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                EnsureVoice();
                return _voice is not null;
            }
        }
    }

    /// <summary>
    /// Immediately interrupts any in-progress speech and asynchronously speaks <paramref name="text"/>.
    /// </summary>
    public void SpeakInterrupt(string text)
    {
        if (SuppressForTest || string.IsNullOrWhiteSpace(text))
            return;

        lock (_gate)
        {
            if (_disposed) return;
            EnsureVoice();
            if (_voice is null) return;
            try
            {
                _voice.Speak(text, SVSFlagsAsync | SVSFPurgeBeforeSpeak);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"WinTTS speak failed: {ex.Message}");
            }
        }
    }

    public void Stop()
    {
        if (SuppressForTest)
            return;

        lock (_gate)
        {
            if (_disposed || _voice is null) return;
            try
            {
                _voice.Speak(string.Empty, SVSFlagsAsync | SVSFPurgeBeforeSpeak);
            }
            catch
            {
                // Ignore stop failures.
            }
        }
    }

    private void EnsureVoice()
    {
        if (_initAttempted || _disposed)
            return;
        _initAttempted = true;

        try
        {
            var t = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (t is null)
                return;

            dynamic? voice = Activator.CreateInstance(t);
            if (voice is null)
                return;

            // Prefer Chinese (zh-CN, LCID 804) voice if installed.
            try
            {
                dynamic voices = voice.GetVoices("Language=804", "");
                if (voices is not null && (int)voices.Count > 0)
                    voice.Voice = voices.Item(0);
            }
            catch
            {
                // Keep system default voice if Chinese voice query fails.
            }

            try
            {
                voice.Rate = 0;
                voice.Volume = 100;
            }
            catch { }

            _voice = voice;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"WinTTS init failed: {ex.Message}");
            _voice = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_voice is not null)
            {
                try { _voice.Speak(string.Empty, SVSFlagsAsync | SVSFPurgeBeforeSpeak); } catch { }
                try { Marshal.FinalReleaseComObject(_voice); } catch { }
                _voice = null;
            }
        }
    }
}