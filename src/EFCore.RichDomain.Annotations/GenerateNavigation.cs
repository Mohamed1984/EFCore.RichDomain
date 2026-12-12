using System;
using System.Collections.Generic;
using System.Text;

namespace EFCore.RichDomain.Annotations
{
    /// <summary>
    /// This attribute is used to generate navigation properties in the generated code.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public class GenerateNavigationAttribute : Attribute
    {
    }
}
