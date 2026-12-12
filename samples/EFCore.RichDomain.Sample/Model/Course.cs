using EFCore.RichDomain.Annotations;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;
using TestModel.DataAccess;

namespace TestModel.Model
{
    [ModelEntity]
    public partial class Course
    {
        public Course(CProgram program)
        {
            _program = program;
        }

        [Key]
        public int Id { set; get; }
        public string Name { set; get; } = string.Empty;

        [GenerateNavigation]
        private CProgram _program = null;

        [GenerateAddRemove]
        [GenerateNavigation]
        internal HashSet<StudentCourse> _studentCourses = new HashSet<StudentCourse>();

        public void addStudent(Student st)
        {
            var stCourse = new StudentCourse(st, this);

            addToStudentCourses(stCourse);
        }

        public void removeStudent(Student st)
        {
            var stCourse = _studentCourses.FirstOrDefault(sc => sc.Student == st);
            if (stCourse != null)
                removeFromStudentCourses(stCourse);


        }

        //public async Task<IReadOnlyCollection<TestModel.Model.StudentCourse>> LoadStudentCourses1Async(Func<IQueryable<TestModel.Model.StudentCourse>, IQueryable<TestModel.Model.StudentCourse>>? subQuery = null)
        //{
        //    bool zeroInitialElements = _studentCourses.Count == 0;

        //    if (_context != null && !_isStudentCoursesLoaded)
        //    {
        //        var ownerEntry = _context.Entry(this);
        //        // a new or untracked owner has no rows in the database
        //        if (ownerEntry.State != EntityState.Added && ownerEntry.State != EntityState.Detached)
        //        {
        //            var query = ownerEntry.Collection(e => e.StudentCourses).Query();
        //            if (subQuery != null)
        //                query = subQuery(query);
        //            var dbItems = await query.ToListAsync();
        //            foreach (var elem in dbItems)
        //            {
        //                // rows removed in this context are still in the database until SaveChanges
        //                if (_context.Entry(elem).State != EntityState.Deleted)
        //                    _studentCourses.Add(elem);
        //            }
        //            // a filtered load must not mark the whole collection as loaded
        //            if (subQuery == null)
        //                _isStudentCoursesLoaded = true;
        //        }
        //    }
        //    // the sub query is applied last, over the union of database rows and in-memory items
        //    return subQuery == null || zeroInitialElements ? _studentCourses : subQuery(_studentCourses.AsQueryable()).ToList();
        //}

        //public IQueryable<TestModel.Model.StudentCourse> StudentCoursesQuery1()
        //{
        //    if (_context != null)
        //    {
        //        var collectionEntry = _context.Entry(this).Collection(e => e.StudentCourses);

        //        var allQuery = collectionEntry.Query().Union(_studentCourses);

        //        return allQuery;
        //    }
        //    return _studentCourses.AsQueryable();
        //}


        //move to generated code
        //public void addStudent(StudentCourse sc)
        //{
        //    _studentCourses.Add(sc);
        //    sc.Student._studentCourses.Add(sc);
        //}

        //public void removeStudent(StudentCourse sc)
        //{
        //    _studentCourses.Remove(sc);
        //    sc.Student._studentCourses.Remove(sc);
        //    _context?.Remove(sc);
        //}
    }
}
