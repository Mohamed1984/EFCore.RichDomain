using System;
using System.Collections.Generic;
using System.Text;
using System.ComponentModel.DataAnnotations;

namespace TestModel.Model
{
    public partial class Teacher
    {
        [Key]
        public int Id { set; get; }
        public string Name { set; get; } = string.Empty;

        //public virtual List<CourseTeacher> CourseTeachers { set; get; } = new List<CourseTeacher>();
    }
}
