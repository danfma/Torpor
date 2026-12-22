using System.Collections.Generic;
using System.Text;

namespace Torpor.Generators.Emission;

/// <summary>Indented text writer for generated C#.</summary>
internal sealed class CodeWriter
{
    private readonly StringBuilder _code = new();
    private int _indent;

    public void Line(string text = "")
    {
        if (text.Length > 0)
        {
            _code.Append(' ', _indent * 4);
        }

        _code.Append(text).Append('\n');
    }

    public void Lines(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            Line(line);
        }
    }

    public void Open(string line)
    {
        Line(line);
        Line("{");
        _indent++;
    }

    /// <summary>Opens a block whose header spans several lines, such as a signature and its constraints.</summary>
    public void Open(IEnumerable<string> header)
    {
        Lines(header);
        Line("{");
        _indent++;
    }

    /// <summary>Closes a block; <paramref name="terminator"/> ends the statement the block is part of.</summary>
    public void Close(string terminator = "")
    {
        _indent--;
        Line("}" + terminator);
    }

    public override string ToString() => _code.ToString();
}
