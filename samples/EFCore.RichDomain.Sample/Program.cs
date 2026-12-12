using Microsoft.EntityFrameworkCore;
using TestModel.DataAccess;
using TestModel.Model;

using System.Threading.Tasks;

DbContextOptionsBuilder<TestContext> optionsBuilder = new();
//optionsBuilder.UseLazyLoadingProxies();
optionsBuilder.UseSqlServer("Server=localhost;Database=TestDatabase;Encrypt=false;Trusted_Connection=True;MultipleActiveResultSets=true");

var context = new TestContext(optionsBuilder.Options);

//context.Database.EnsureDeleted();

context.Database.EnsureCreated();

//var p =await context.Programs.FirstAsync();

//var cs = await p.LoadCoursesAsync(x=>x.Where(c => c.Name == "Math"));

CProgram program = new CProgram("Mechatronics");

var course = new Course(program);

course.Name = "Physics";

var st = new Student();
st.Name = "John";

course.addStudent(st);

context.Students.Add(st);

context.SaveChanges();

int cc = 1;