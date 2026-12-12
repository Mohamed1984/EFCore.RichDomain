using EFCore.RichDomain.Annotations;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace TestModel.Model;

[ModelEntity]
[PrimaryKey("StudentId", "CourseId")]
public partial class StudentCourse
{
    public StudentCourse(Student student, Course course)
    {
        _student = student;
        _course = course;
    }

    [GenerateNavigation]
    private Student _student;

    [GenerateNavigation]
    private Course _course;

}
