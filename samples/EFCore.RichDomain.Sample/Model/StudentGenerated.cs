using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace TestModel.Model;

public partial class Student : EntityBase
{
    internal StudentCourse addStudentCourse(Course course)
    {
        var sc = new StudentCourse(this,course);

        _studentCourses.Add(sc);

        _context?.Add(sc);

        //_studentCoursesModified = true;

        return sc;
    }

    internal void removeStudentCourse(StudentCourse course)
    {
        if (_studentCourses.Contains(course))
            _studentCourses.Remove(course);

        _context?.Set<StudentCourse>().Remove(course);

        //_studentCoursesModified = true;
    }

    //public HashSet<StudentCourse> _studentCourses = new HashSet<StudentCourse>();
    

    //private IQueryable<StudentCourse> __StudentCourses_DB_Query
    //{
    //    get
    //    {
    //        Debug.Assert(_context != null, "_context should not be null");
    //        return _context.Set<StudentCourse>().Where(e => e.Student.Id == Id);
    //    }
    //}

    //private bool _studentCoursesModified = false;

    //public async Task LoadStudentCoursesAsync()
    //{
    //    var dbItems = await __StudentCourses_DB_Query.ToArrayAsync();
    //    foreach (var item in dbItems)
    //        _studentCourses.Add(item);
    //    __StudentCourses_DB_Loaded = true;
    //}

    //private bool __StudentCourses_DB_Loaded = false;

    //public partial IEnumerable<StudentCourse> StudentCourses
    //{
    //    get
    //    {
    //        if (_context != null && __StudentCourses_DB_Loaded==false)
    //        {
    //            var dbItems = __StudentCourses_DB_Query.ToArray();
    //            foreach (var item in dbItems)
    //                _studentCourses.Add(item);
    //            __StudentCourses_DB_Loaded = true;
    //        }
    //        return _studentCourses;
    //    }
    //}
    //public async Task<IQueryable<StudentCourse>> StudentCoursesQuery()
    //{
    //    //for performance reasons, we address frequent special cases separately
    //    if (_context == null)//new entity not yet tracked by a context
    //        return _studentCourses.AsQueryable();
    //    else//context exists
    //    {
    //        if (_studentCoursesModified)
    //        {
    //            //foreach (var e in _studentCourses)
    //            //    _context.Add(e);
    //            await _context.SaveChangesAsync();
    //        }
    //        return __StudentCourses_DB_Query;
    //    }
    //}

    //public override void OnSaved()
    //{
    //    _studentCourses.Clear();
    //}
    
}
