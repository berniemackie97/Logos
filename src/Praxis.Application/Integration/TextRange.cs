namespace Praxis.Application.Integration;

/// <summary>Byte ranges over stored UTF-8 text that never split a character.</summary>
public readonly record struct TextRange(int Offset, int Length)
{
    private const int LeadingContext = 200;
    private const int PassageBytes = 480;
    private const int OpenBytes = 64 * 1024;
    private const int OpenLeadingContext = 1024;

    public static bool IsBoundary(ReadOnlySpan<byte> text, int offset) =>
        offset == text.Length || (offset >= 0 && offset < text.Length && (text[offset] & 0xC0) != 0x80);

    /// <summary>Whether the range lies inside the text and starts and ends on character boundaries.</summary>
    public bool Fits(ReadOnlySpan<byte> text) =>
        Offset >= 0 && Length > 0 && Offset < text.Length && Length <= text.Length - Offset &&
        IsBoundary(text, Offset) && IsBoundary(text, Offset + Length);

    /// <summary>The passage cited for a match: its line where short, otherwise a window around it.</summary>
    public static TextRange Passage(ReadOnlySpan<byte> text, int matchOffset)
    {
        int earliest = Math.Max(0, matchOffset - LeadingContext);
        int line = text[earliest..matchOffset].LastIndexOf((byte)'\n');
        int start = Forward(text, line < 0 ? earliest : earliest + line + 1);
        int latest = Math.Min(text.Length, start + PassageBytes);
        int end = text[matchOffset..latest].IndexOf((byte)'\n');
        int stop = Backward(text, end < 0 ? latest : matchOffset + end);
        return new TextRange(start, Math.Max(stop - start, 1));
    }

    /// <summary>The text returned when a citation is opened: the cited range with surrounding context.</summary>
    public TextRange OpenWindow(ReadOnlySpan<byte> text)
    {
        int start = Forward(text, Math.Max(0, Offset - OpenLeadingContext));
        return new TextRange(start, Backward(text, Math.Min(text.Length, start + OpenBytes)) - start);
    }

    private static int Forward(ReadOnlySpan<byte> text, int offset)
    {
        while (!IsBoundary(text, offset))
        {
            offset++;
        }

        return offset;
    }

    private static int Backward(ReadOnlySpan<byte> text, int offset)
    {
        while (!IsBoundary(text, offset))
        {
            offset--;
        }

        return offset;
    }
}
