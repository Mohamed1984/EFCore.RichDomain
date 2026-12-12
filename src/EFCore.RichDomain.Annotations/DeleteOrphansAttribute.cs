using System;

namespace EFCore.RichDomain.Annotations
{
    /// <summary>
    /// On the dependent's reference to its owner in a one-to-one relationship (the field with <c>[ForeignKey]</c>):
    /// the generator puts <c>[DeleteBehavior(DeleteBehavior.ClientCascade)]</c> on the generated property, so EF Core
    /// deletes a dependent that its owner replaced (an orphan). EF's own <c>[DeleteBehavior]</c> is valid on
    /// properties only, so it cannot be written on the field.
    /// <para>
    /// Also set <c>ChangeTracker.DeleteOrphansTiming = CascadeTiming.OnSaveChanges</c> in the context's constructors:
    /// with the default (<c>Immediate</c>), a replaced dependent moved to another owner afterwards is still deleted.
    /// ClientCascade also deletes a loaded dependent when its owner is deleted; the database constraint stays NO ACTION.
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public class DeleteOrphansAttribute : Attribute
    {
    }
}
