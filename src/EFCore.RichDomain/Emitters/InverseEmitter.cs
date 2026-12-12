using System.Collections.Generic;
using EFCore.RichDomain.Model;

namespace EFCore.RichDomain.Emitters;

/// <summary>
/// Emits the lines that keep a navigation's inverse collections in step: <c>{target}.{set}.{op}(this);</c> per inverse.
/// Inverses that differ per subclass never reach here: those members are overridden in each subclass
/// (<see cref="EntityGraph.IsPerSubclass"/>), where the inverse is a single typed set.
/// </summary>
internal static class InverseEmitter
{
    /// <param name="target">The expression owning the inverse set, e.g. <c>teacher</c> or <c>_registrar?</c>.</param>
    public static void Emit(IndentedWriter w, IEnumerable<NavEnd> inverses, string target, string op)
    {
        foreach (var inverse in inverses)
            w.Line($"{target}.{inverse.Nav.FieldName}.{op}(this);");
    }
}
