using System.Text;

namespace EFCore.RichDomain.Emitters;

/// <summary>
/// Tiny indentation-aware <see cref="StringBuilder"/> wrapper shared by every emitter.
/// Not a full pretty-printer — just enough to avoid threading "    " literals everywhere.
/// </summary>
internal sealed class IndentedWriter
{
    private readonly StringBuilder _sb;
    private int _indent;

    public IndentedWriter(StringBuilder sb, int initialIndent = 0)
    {
        _sb = sb;
        _indent = initialIndent;
    }

    public void Indent() => _indent++;
    public void Outdent() => _indent = _indent == 0 ? 0 : _indent - 1;

    public IndentedWriter Line(string text = "")
    {
        if (text.Length > 0)
            _sb.Append(' ', _indent * 4);
        _sb.AppendLine(text);
        return this;
    }

    public IndentedWriter Blank()
    {
        _sb.AppendLine();
        return this;
    }

    public IndentedWriter OpenBrace()
    {
        Line("{");
        Indent();
        return this;
    }

    public IndentedWriter CloseBrace()
    {
        Outdent();
        Line("}");
        return this;
    }
}
