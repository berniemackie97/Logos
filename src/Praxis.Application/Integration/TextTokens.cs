using System.Buffers;
using System.Text;

namespace Praxis.Application.Integration;

/// <summary>Finds the byte range of the n-th token of stored UTF-8 text, with the tokenizer's own character classes.</summary>
public static class TextTokens
{
    /// <summary>How many characters are read between looks at the cancellation token.</summary>
    public const int CancellationInterval = 1024;

    /// <summary>
    /// The byte range of token <paramref name="index"/> (counting from 0), or null when the text has fewer tokens.
    /// One pass over the text, which observes the token every <see cref="CancellationInterval"/> characters.
    /// </summary>
    public static (int Offset, int Length)? Find(ReadOnlySpan<byte> text, int index, Func<Rune, TokenClass> classify,
        CancellationToken cancellationToken = default)
    {
        if (index < 0)
        {
            return null;
        }

        int seen = 0;
        int start = -1;
        int position = 0;
        int characters = 0;
        while (position < text.Length)
        {
            if (++characters % CancellationInterval == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            OperationStatus status = Rune.DecodeFromUtf8(text[position..], out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = Math.Max(consumed, 1);
            }

            TokenClass kind = classify(rune);
            bool inside = kind == TokenClass.Start || (kind == TokenClass.Continue && start >= 0);
            if (inside && start < 0)
            {
                start = position;
            }
            else if (!inside && start >= 0)
            {
                if (seen++ == index)
                {
                    return (start, position - start);
                }

                start = -1;
            }

            position += consumed;
        }

        return start >= 0 && seen == index ? (start, text.Length - start) : null;
    }
}
