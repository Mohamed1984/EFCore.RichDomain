using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Text;
using TestModel.Model;

namespace TestModel.DataAccess;

public class TestContext : DbContext
{
    public TestContext(DbContextOptions<TestContext> options) : base(options)
    {
    }



    public DbSet<CProgram> Programs { get; set; }
    public DbSet<Course> Courses { get; set; }
    public DbSet<Student> Students { get; set; }
    //public DbSet<Teacher> Teachers { get; set; }

    //public DbSet<StudentCourse> StudentCourses { get; set; }
    //public DbSet<CourseTeacher> CourseTeachers { get; set; }
}


//public class TestContextSaveChangesInterceptor: SaveChangesInterceptor
//{
//    public async override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
//    {
//        var entries = eventData.Context.ChangeTracker.Entries<EntityBase>()
//            .Where(e => e.State == EntityState.Added 
//            || e.State == EntityState.Modified);

//        var ret=await base.SavedChangesAsync(eventData, result, cancellationToken);

//        foreach(var entry in entries)
//            entry.Entity.OnSaved();
        
//        return ret;
//    }
//}
