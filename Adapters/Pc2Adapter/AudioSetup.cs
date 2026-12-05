namespace Pc2Adapter;

public enum Pc2DefaultSource
{
    PC = 0,
    None = 1,
    ML = 2,
}

/// <summary>
/// Sound values of the PC2 as BeoControl stores them: volume, bass, treble, balance, loudness, plus the startup source.
/// Handed to MLsrv as its start values (DefaultVolume …).
/// </summary>
public class AudioSetup
{
    /// <summary>Volume level 0–63. Default 40.</summary>
    public byte Volume  { get; set; } = 40;

    /// <summary>Bass adjustment, signed (-n to +n). Default 0 = flat.</summary>
    public sbyte Bass    { get; set; } = 0;

    /// <summary>Treble adjustment, signed (-n to +n). Default 0 = flat.</summary>
    public sbyte Treble  { get; set; } = 0;

    /// <summary>Balance, signed. 0 = center. Default 0.</summary>
    public sbyte Balance { get; set; } = 0;

    /// <summary>Loudness boost on/off. Default false.</summary>
    public bool  Loudness { get; set; } = false;

    /// <summary>Former PC2 SET_NODE option of dotnet_pc2; kept for stored settings, not used with MLsrv.</summary>
    public byte NodeOption { get; set; } = 0;

    /// <summary>Startup source behavior: local PC, Masterlink, or no automatic source activation.</summary>
    public Pc2DefaultSource DefaultSource { get; set; } = Pc2DefaultSource.None;
}
