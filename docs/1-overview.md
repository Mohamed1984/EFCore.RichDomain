# 1. Overview

## Design philosophy: write the model as if every entity were in memory

> **Write business logic as plain object-oriented code over an object graph that's entirely in memory. The generator's job is to make that assumption hold.**

Business code navigates references and collections, calls methods on related objects, and relies on encapsulation, polymorphism and aggregates, the way it would if the whole model lived in memory. It doesn't use the `DbContext`, queries, repositories or foreign-key values. The database is a persistence detail behind the graph.

Three guarantees make the assumption true:

1. **Whatever isn't in memory yet is loaded when you reach for it.** Every navigation loads itself on first access, through the entity's own `DbContext`.
2. **The graph is never stale.** Every change updates both ends of the relationship and the foreign key immediately, tracked or not. Code never sees a course whose `Department` disagrees with the department's `Courses`.
3. **Nothing reaches the database until `SaveChanges`.** During a business operation, the in-memory graph *is* the truth. `SaveChanges` makes it permanent in one unit of work.

The one concession to the database is `await`. Loading may do I/O, so business code calls `await Load{Name}Async()` instead of reading the property. The code keeps the shape of an in-memory traversal:

```csharp
// Not this: a service thinking in queries and keys
var enrolled = await db.Enrollments.CountAsync(e => e.CourseId == courseId);
if (enrolled >= course.Capacity) throw new ValidationException("The course is full.");
db.Enrollments.Add(new Enrollment { StudentId = studentId, CourseId = courseId });

// This: the entity, thinking in objects
public partial class Course
{
    public async Task<Enrollment> EnrollAsync(Student student)
    {
        if ((await LoadEnrollmentsAsync()).Count >= Capacity)
            throw new ValidationException($"{this} is full.");
        if (await student.HasPassedAsync(this))
            throw new ValidationException($"{student} already passed {this}.");
        return new Enrollment(student, this);   // now in both student.Enrollments and course.Enrollments
    }
}
```

What follows from this:
- **Rules live with the data they govern**, as methods on the entities, not in services. See [Best practices](4-best-practices.md).
- **Loading strategy is an optimization, not logic.** `Include` and filtered loads are chosen at the boundary, by the code that starts the operation. They make the same business code faster without changing what it means. When a collection is genuinely too large to load, a filtered load or a query is a deliberate, local exception.
- **The model can be tested without a database.** An object graph built in a test is a valid world: entities created in code don't try to load, and every relationship is already consistent.

## Purpose

A rich domain model keeps business rules inside the entities: an `Order` knows how to add a line, a `Course` checks its own prerequisites, and services only load an aggregate, call a method and save. EF Core can persist such models (backing fields, private setters, constructors), but it leaves the hard parts of the object graph to you. EFCore.RichDomain generates those parts.

You write this:

```csharp
[ModelEntity]
public partial class Course
{
    internal Course(Department department, string title) { Department = department; Title = title; }

    [Key] public int Id { get; private set; }
    public string Title { get; private set; } = "";

    [GenerateNavigation] internal Department _department = null!;
}
```

and the generator adds, in a partial class:

- `public Department Department { get; internal set; }`. The getter loads the department on first access. The setter writes the foreign key, removes the course from its old department's `Courses` and adds it to the new one's.
- `public Task<Department> LoadDepartmentAsync(...)`, the asynchronous loader.
- `public int DepartmentId { get; private set; }`, a foreign-key property that always matches the navigation.
- A constructor through which EF Core gives the entity its `DbContext`, so it can load its own relationships.

On the other side, `Department.Courses` becomes a read-only collection. With `[GenerateAddRemove]`, it also gets private `addToCourses` and `removeFromCourses` methods for the department's own business methods to call. An analyzer rejects code that edits the backing fields directly.

## The gap it closes

### 1. The in-memory graph is inconsistent until EF looks at it

EF Core repairs the two ends of a relationship ("fix-up") only when it detects changes: in `SaveChanges`, `Entry()`, `DetectChanges()` or a query. Between those points the graph contradicts itself:

```csharp
course.Department = mathematics;   // plain EF: physics.Courses still contains the course,
                                   // mathematics.Courses doesn't, and course.DepartmentId is the old value
```

Business rules that run in that window see wrong data. Objects that aren't tracked yet, like a new aggregate built in code before `Add`, aren't fixed up until they're added. With the generator, the setter updates both collections and the foreign key immediately, tracked or not.

### 2. Lazy loading costs encapsulation, or a lot of code

EF's lazy-loading proxies need `virtual` navigations, unsealed classes and generated subclasses, and they load synchronously only. Injecting `ILazyLoader` instead means writing the same loading code for every navigation by hand. Explicit loading (`context.Entry(x).Collection(...).LoadAsync()`) needs the `DbContext`, which keeps loading, and with it the business logic, in services.

The generator gives every navigation a getter that loads once, and an async `Load{Name}Async()` callable from inside the entity. A business method can load what it needs:

```csharp
public async Task AddPrerequisiteAsync(Course prerequisite)
{
    var prerequisites = await LoadPrerequisitesAsync();
    if (prerequisites.Contains(prerequisite)) return;
    ...
}
```

### 3. Foreign-key properties drift from navigations

A model with both `Department` and `DepartmentId` has two sources of truth. Plain EF reconciles them only at `DetectChanges`. Generated foreign-key properties have private setters, and only the navigation's setter writes them.

### 4. Encapsulated collections are boilerplate

Exposing `ICollection<T>` lets any code add or remove items without the aggregate's rules. The safe version needs per relationship:
- a private field;
- a read-only property;
- add and remove methods that update the other end too;
- for many-to-many, code that loads a pair before removing it.

The generator writes all of it, and the DDD006 analyzer stops code from bypassing it.

## What it is not

- **Not a mapping tool.** EF Core still maps the model. The generator reads the relationships from data annotations (`[Key]`, `[ForeignKey]`, `[InverseProperty]`) and doesn't see fluent configuration (see [Limitations](5-limitations.md)).
- **Not a runtime library.** All the code is generated at compile time into your own partial classes. The only runtime dependency is the small annotations assembly.
- **Not a repository layer.** The `DbContext` stays your unit of work.

Next: [Quick start](2-quick-start.md).
