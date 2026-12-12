using EFCore.RichDomain.Annotations;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace TestModel.Model
{
    [ModelEntity]
    public partial class CProgram
    {
        public CProgram(string name)
        {
            Name = name;
        }

        [Key]
        public int Id { set; get; }
        public string Name { set; get; } = string.Empty;

        [GenerateAddRemove]
        [GenerateNavigation]
        internal HashSet<Course> _courses=new HashSet<Course>();

        //move to generated code
        //private void addCourse(Course c)
        //{
        //    _courses.Add(c);
        //}

        //private void removeCourse(Course c)
        //{
        //    _courses.Remove(c);
        //    _context?.Remove(c);
        //}
    }

}
