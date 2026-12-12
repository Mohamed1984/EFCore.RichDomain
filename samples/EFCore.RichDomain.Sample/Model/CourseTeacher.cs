using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Text;

namespace TestModel.Model;

[PrimaryKey("CourseId", "TeacherId")]
public partial class CourseTeacher
{
    public virtual Course Course { set; get; }
    public virtual Teacher Teacher { set; get; }
}
