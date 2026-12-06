using System.Text.RegularExpressions;

using BeoControl.Interfaces;

using MLsrv;
using MLsrvControl;

namespace Pc2Adapter;

/// <summary>
/// Wraps the MasterLink server MLsrv (rebuild of the original B&amp;O BeoIpcML) as an <see cref="IDevice"/>, through
/// its high-level control MLsrvControl. MLsrv owns the box thread; every command is posted to it, every event arrives
/// from it.
/// </summary>
public sealed class Pc2Device : IDevice
{
    // SystemConfiguration 3 = PC as ordinary Master Link node.
    private const byte SystemConfiguration = 3;

    // Telegrams as the original shows them: debug lines "TX: … [Raw …]" / "RX: … [Raw …]" of the USB proxy.
    private static readonly Regex TelegramLine = new(@": (TX|RX): (?!IGNORING).*\[Raw ([0-9A-F ]*)\]$");

    private readonly AudioSetup _audioSetup;
    private TMLserverControl? _control;
    private SourceStatusMessage? _lastMlSource;   // last source reported from Masterlink
    private byte _lastMlSourceId;                 // to return to it after the local input

    public bool IsConnected { get; private set; }
    public DeviceInfo Info { get; private set; } = new(DeviceType.PC2, "PC2", null);

    public event Action<StatusMessage>? OnStatusChanged;
    public event Action<LogMessage>? OnLog;

    /// <summary>Raised when the user issues a "store" command so the caller can persist audio settings.</summary>
    public event Action<AudioSetup>? OnStore;

    /// <summary>Raised when the box reports new sound values.</summary>
    public event Action<AudioSetup>? OnAudioSetupChanged;

    /// <summary>Current speaker and audio routing state of the PC2.</summary>
    public Pc2RoutingState Routing => _control?.Admin.BOaudio is { } a
        ? new(a.PowerLinkPower, a.SpeakerMute,
              a.SoundSwSource == (byte)SoundSwSource.MasterLink,
              a.SoundSwSource == (byte)SoundSwSource.PcInput)
        : new(false, false, false, false);

    /// <summary>Current audio parameters (vol/bass/treble/balance/loudness).</summary>
    public AudioSetup CurrentAudioSetup => _audioSetup;

    public Pc2Device(AudioSetup? initialAudioSetup = null)
    {
        _audioSetup = initialAudioSetup ?? new AudioSetup();
    }

    public async Task Connect()
    {
        try
        {
            var settings = new TMLserverSettings();
            settings.Load(TMLserverSettings.BeoLinkPC, "DefaultVolume", _audioSetup.Volume);
            settings.Load(TMLserverSettings.BeoLinkPC, "DefaultBass", _audioSetup.Bass);
            settings.Load(TMLserverSettings.BeoLinkPC, "DefaultTreble", _audioSetup.Treble);
            settings.Load(TMLserverSettings.BeoLinkPC, "DefaultBalance", _audioSetup.Balance);
            settings.Load(TMLserverSettings.BeoLinkPC, "DefaultLoudness", _audioSetup.Loudness ? 1 : 0);

            var control = new TMLserverControl(settings, SystemConfiguration);
            _control = control;

            control.Admin.PostOffice.USBproxy.SetDebug(true);
            control.Admin.PostOffice.USBproxy.OnDebug += (_, line) =>
            {
                if (TelegramLine.Match(line) is { Success: true } m)
                    OnLog?.Invoke(new LogMessage(LogLevel.Debug, $"PC2 {m.Groups[1].Value} {m.Groups[2].Value.Replace(" ", "")}"));
            };
            control.Warning += (code, text) =>
                OnLog?.Invoke(new LogMessage(LogLevel.Warning, $"PC2 warning {code}: {text}"));
            control.ThreadException += ex =>
                OnLog?.Invoke(new LogMessage(LogLevel.Error, $"PC2: {ex.Message}"));
            control.ConnectedChanged += connected => IsConnected = connected;
            control.SourceChanged += (source, position) => SourceChanged(control, source, position);
            control.SoundChanged += () => SoundChanged(control);

            if (!await control.Connect(TimeSpan.FromSeconds(5)))
                throw new InvalidOperationException("PC2 device not found (VID=0x0CD4, PID=0x0101)");
            IsConnected = true;

            OnStatusChanged?.Invoke(new DeviceStatusMessage(
                DeviceStatus.Connected,
                $"● PC2 connected  {CreateAudioSetupMessage(_audioSetup).Text}"));
            ApplyDefaultSource();
        }
        catch (Exception ex)
        {
            IsConnected = false;
            OnLog?.Invoke(new LogMessage(LogLevel.Error, $"PC2 connect failed: {ex.Message}"));
            StopControl();
        }
    }

    public void CancelAutoDetect() { /* PC2 connects directly, nothing to cancel */ }

    public void Disconnect()
    {
        StopControl();
        IsConnected = false;
        OnStatusChanged?.Invoke(new DeviceStatusMessage(DeviceStatus.Disconnected, "○ PC2 disconnected"));
    }

    public void SendCommand(string cmd, string? arg = null)
    {
        var n = arg is not null && int.TryParse(arg, out var parsed) ? parsed : 0;
        if (!RunCommand(cmd.ToLowerInvariant(), n))
        {
            OnLog?.Invoke(new LogMessage(LogLevel.Warning, $"PC2: unknown command '{cmd}'"));
            return;
        }

        if (string.Equals(cmd, "pc", StringComparison.OrdinalIgnoreCase))
            OnStatusChanged?.Invoke(new SourceStatusMessage("pc"));
        // Back from the local input: the Masterlink source doesn't report itself again by itself.
        else if (string.Equals(cmd, "on", StringComparison.OrdinalIgnoreCase) && _lastMlSource is not null)
            OnStatusChanged?.Invoke(_lastMlSource);
    }

    public void Dispose() => Disconnect();

    // Translates a BeoControl command into MLsrvControl calls. False if the command is unknown.
    private bool RunCommand(string cmd, int arg)
    {
        if (_control is not { } c)
            return true;
        var steps = arg > 0 ? arg : 1;
        switch (cmd)
        {
            case "pc":
                c.Local(true);
                return true;
            case "on":
                c.Local(false);
                // After the local input is off (box thread): back to the last Masterlink source if none runs.
                c.Post(() =>
                {
                    if (_lastMlSourceId != 0 && c.ActiveSource == 0)
                        c.Play(_lastMlSourceId);
                });
                return true;
            case "vol+" or "vol++" or "v+":
                Repeat(steps, c.VolumeUp);
                return true;
            case "vol-" or "vol--" or "v-":
                Repeat(steps, c.VolumeDown);
                return true;
            case "bass+" or "bas+":
                Repeat(steps, c.BassUp);
                return true;
            case "bass-" or "bas-":
                Repeat(steps, c.BassDown);
                return true;
            case "treble+" or "tre+":
                Repeat(steps, c.TrebleUp);
                return true;
            case "treble-" or "tre-":
                Repeat(steps, c.TrebleDown);
                return true;
            case "balance+" or "bal+":
                Repeat(steps, c.BalanceRight);
                return true;
            case "balance-" or "bal-":
                Repeat(steps, c.BalanceLeft);
                return true;
            case "loudness" or "loud":
                c.Post(() => c.SetLoudness(!c.Loudness));
                return true;
            case "loudness+" or "lou+" or "l+":
                c.SetLoudness(true);
                return true;
            case "loudness-" or "lou-" or "l-":
                c.SetLoudness(false);
                return true;
            case "mute":
                c.Mute();
                return true;
            case "off" or "standby":
                c.Local(false);
                c.Standby();
                return true;
            case "alloff" or "allstandby":
                c.AllStandby();
                return true;
            case "store":
                c.SaveDefaults();
                OnStore?.Invoke(_audioSetup);
                return true;
        }

        if (SourceIds.TryGetValue(cmd, out var source))
        {
            if (!c.Play(source))
                OnLog?.Invoke(new LogMessage(LogLevel.Warning,
                    $"PC2: source '{cmd}' does not exist with SystemConfiguration {SystemConfiguration}"));
            return true;
        }

        if (KeyCodes.TryGetValue(cmd, out var key))
        {
            if (key <= 9)
                c.Number(key);
            else
                c.Key(key);
            return true;
        }

        return false;
    }

    // At startup: activate the configured default source (local PC input or the last Masterlink source).
    private void ApplyDefaultSource()
    {
        switch (_audioSetup.DefaultSource)
        {
            case Pc2DefaultSource.PC:
                RunCommand("pc", 0);
                OnStatusChanged?.Invoke(new SourceStatusMessage("pc"));
                break;
            case Pc2DefaultSource.ML:
                RunCommand("on", 0);
                break;
        }
    }

    private void SourceChanged(TMLserverControl control, byte source, int position)
    {
        if (source == 0)
            return;
        if (!CommandNames.TryGetValue(source, out var command))
        {
            OnLog?.Invoke(new LogMessage(LogLevel.Debug, $"PC2: unknown source id 0x{source:X2}"));
            return;
        }

        _lastMlSourceId = source;
        _lastMlSource = new SourceStatusMessage(command, position is > 0 and not 0xFF ? position : null);
        if (control.LocalSelected)
            return;
        OnStatusChanged?.Invoke(_lastMlSource);
    }

    private void SoundChanged(TMLserverControl control)
    {
        _audioSetup.Volume = (byte)control.Volume;
        _audioSetup.Bass = (sbyte)control.Bass;
        _audioSetup.Treble = (sbyte)control.Treble;
        _audioSetup.Balance = (sbyte)control.Balance;
        _audioSetup.Loudness = control.Loudness;
        OnAudioSetupChanged?.Invoke(_audioSetup);
        OnStatusChanged?.Invoke(CreateAudioSetupMessage(_audioSetup));
    }

    private void StopControl()
    {
        if (_control is not { } c)
            return;
        _control = null;
        c.Disconnect();
    }

    private static void Repeat(int count, Action action)
    {
        for (var i = 0; i < count; i++)
            action();
    }

    private static AudioSetupMessage CreateAudioSetupMessage(AudioSetup setup) =>
        new(setup.Volume, setup.Bass, setup.Treble, setup.Balance, setup.Loudness);

    // BeoControl source commands → Masterlink source number (as dotnet_pc2 SourceNames.FromCommand).
    private static readonly Dictionary<string, byte> SourceIds = new()
    {
        ["tv"] = 0x0B, ["vmem"] = 0x15, ["vtape"] = 0x15, ["vtape2"] = 0x16, ["dvd2"] = 0x16,
        ["dtv"] = 0x1F, ["sat"] = 0x1F, ["dvd"] = 0x29, ["vaux"] = 0x33, ["v.aux"] = 0x33, ["dtv2"] = 0x33,
        ["vaux2"] = 0x3E, ["doorcam"] = 0x3E,
        ["radio"] = 0x6F, ["amem"] = 0x79, ["tape"] = 0x79, ["atape"] = 0x79, ["atape2"] = 0x7A, ["amem2"] = 0x7A,
        ["cd"] = 0x8D, ["aaux"] = 0x97, ["aux"] = 0x97, ["a.aux"] = 0x97, ["nradio"] = 0xA1, ["phono"] = 0xA1,
    };

    // Masterlink source number → BeoControl source command (as dotnet_pc2 SourceNames.CommandFromId).
    private static readonly Dictionary<byte, string> CommandNames = new()
    {
        [0x0B] = "tv", [0x15] = "vtape", [0x16] = "vtape2", [0x1F] = "sat", [0x29] = "dvd", [0x33] = "v.aux",
        [0x3E] = "doorcam", [0x47] = "pc", [0x6F] = "radio", [0x79] = "atape", [0x7A] = "atape2", [0x8D] = "cd",
        [0x97] = "a.aux", [0xA1] = "phono",
    };

    // BeoControl key commands → Beo4 key code, sent to the running source (as dotnet_pc2 Pc2Core.KeyFromCommand).
    private static readonly Dictionary<string, byte> KeyCodes = new()
    {
        ["0"] = 0x00, ["1"] = 0x01, ["2"] = 0x02, ["3"] = 0x03, ["4"] = 0x04,
        ["5"] = 0x05, ["6"] = 0x06, ["7"] = 0x07, ["8"] = 0x08, ["9"] = 0x09,
        ["up"] = 0x1E, ["down"] = 0x1F, ["left"] = 0x32, ["right"] = 0x34, ["go"] = 0x35, ["play"] = 0x35,
        ["stop"] = 0x36, ["record"] = 0x37, ["menu"] = 0x5C, ["exit"] = 0x32, ["return"] = 0x32, ["select"] = 0x35,
        ["red"] = 0xD9, ["green"] = 0xD5, ["blue"] = 0xD8, ["yellow"] = 0xD4,
    };
}

/// <summary>PC2 speaker and routing state: what the speakers play (Masterlink and/or the local input).</summary>
public sealed record Pc2RoutingState(bool SpeakersOn, bool Muted, bool FromMasterlink, bool Local);
