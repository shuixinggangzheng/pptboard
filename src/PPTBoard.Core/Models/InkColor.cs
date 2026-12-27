namespace PPTBoard.Core.Models;

public readonly record struct InkColor(byte A, byte R, byte G, byte B)
{
    public static readonly InkColor Red = new(255, 0xE5, 0x39, 0x35);
    public static readonly InkColor Blue = new(255, 0x1E, 0x88, 0xE5);
    public static readonly InkColor Black = new(255, 0x00, 0x00, 0x00);
    public static readonly InkColor White = new(255, 0xFF, 0xFF, 0xFF);

    public static readonly InkColor[] Presets = [Red, Blue, Black];

    /// <summary>Win32 COLORREF (0x00BBGGRR) for Office COM PointerColor.RGB.</summary>
    public uint ToColorRef() => (uint)((B << 16) | (G << 8) | R);

    public InkColor WithAlpha(byte a) => new(a, R, G, B);

    public string ToHex() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}
