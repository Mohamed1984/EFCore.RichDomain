using System;

namespace EFCore.RichDomain.Annotations
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public class GenerateAddRemoveAttribute : Attribute
    {

    }
}
