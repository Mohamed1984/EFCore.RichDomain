using EFCore.RichDomain.Annotations;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace TestModel.Model
{
    [ModelEntity]
    public partial class Student
    {
        public Student()
        {
        }
        [Key]
        public int Id { set; get; }
        public string Name { set; get; } = string.Empty;

        [GenerateNavigation]
        internal HashSet<StudentCourse> _studentCourses = new HashSet<StudentCourse>();


    }
}
