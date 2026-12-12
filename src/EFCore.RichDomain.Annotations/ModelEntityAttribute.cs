using System;
using System.Collections.Generic;
using System.Text;

namespace EFCore.RichDomain.Annotations
{
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public class ModelEntityAttribute : Attribute
    {
    }
}
