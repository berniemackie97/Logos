namespace Praxis.Application.Integration;

/// <summary>How a tokenizer treats a code point: it ends a token, can start one, or only continues one (a combining mark).</summary>
public enum TokenClass
{
    Separator,
    Start,
    Continue
}
