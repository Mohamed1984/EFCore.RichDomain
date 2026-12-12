# Many-to-one and one-to-many

A reference on the child (many) side, and optionally a collection on the parent (one) side.

```csharp
[ModelEntity] public partial class Department
{
    [Key] public int Id { get; private set; }

    [GenerateNavigation, GenerateAddRemove, InverseProperty("Department")]
    internal HashSet<Course> _courses = new();
}

[ModelEntity] public partial class Course
{
    internal Course(Department department) { Department = department; }

    [Key] public int Id { get; private set; }

    [GenerateNavigation] internal Department _department = null!;   // required
    [GenerateNavigation] internal Teacher? _coordinator;             // optional, no inverse collection
}
```

## Pairing

The reference and the collection are paired the way EF Core pairs them:
1. `[InverseProperty]` on either side;
2. otherwise by convention, when there's exactly one unannotated navigation in each direction between the two types.

When the parent has collections of the child type but the reference can't be paired, DDD004 warns: add `[InverseProperty]`. A reference with no inverse collection, like `_coordinator` above, is allowed and needs nothing.

## The reference (child side)

### Setter

```csharp
public Department Department
{
    get { ... }
    internal set
    {
        _departmentId = value.Id;                    // 1. foreign key first, even when unchanged
        if (ReferenceEquals(_department, value)) { _isDepartmentLoaded = true; return; }
        _department?._courses.Remove(this);          // 2. leave the old parent's collection
        value._courses.Add(this);                    // 3. join the new one's
        _department = value;
        _isDepartmentLoaded = true;
    }
}
```

- **The foreign key is written first**, before the unchanged check. Assigning null to an optional reference that was never loaded (field null, so "unchanged") still clears the stored key.
- **The parent's collection is updated even if it isn't loaded.** A later load adds only the rows EF doesn't track yet, so the in-memory change survives.
- **A new parent not saved yet** has key 0 (or its default). The foreign key is written as 0, and EF puts the real key in at `SaveChanges`.
- **EF never runs this setter.** It writes the backing fields directly when it loads or fixes up, so materialization has no side effects.

### Getter and loader

The getter loads the parent on first read: a synchronous query, once, and only when the entity is tracked (`_context` set) and the value isn't already in memory. An `Include` or an earlier load counts, and so does an assignment. `LoadDepartmentAsync()` does the same asynchronously and accepts includes:

```csharp
var department = await course.LoadDepartmentAsync(q => q.Include(d => d.Faculty));
```

In business code, prefer the async loader. See [Best practices](../4-best-practices.md#load-asynchronously).

### Identifying references

When every foreign-key column of a reference is part of the entity's primary key, the reference identifies the entity and can't change. The generator emits `init` instead of `set`:

```csharp
[ModelEntity, PrimaryKey(nameof(StudentId), nameof(CourseId))]
public partial class Enrollment
{
    public Enrollment(Student student, Course course) { Student = student; Course = course; }

    [GenerateNavigation] internal Student _student = null!;   // StudentId: part of the key
    [GenerateNavigation] internal Course _course = null!;     // CourseId: part of the key
}
```

Here `StudentId` and `CourseId` are generated foreign-key properties that also form the primary key.

## The collection (parent side)

`Courses` is an `IReadOnlyCollection<Course>`: reading it loads the collection once. `LoadCoursesAsync()` loads it asynchronously. With a filter, it loads only matching rows and returns matching items from memory plus database:

```csharp
var active = await department.LoadCoursesAsync(q => q.Where(c => c.IsActive));
```

A filtered load leaves the collection marked not loaded. The next unfiltered read loads the rest.

## Add and remove

`[GenerateAddRemove]` on the collection generates two private methods:

```csharp
private void addToCourses(Course course)
{
    _courses.Add(course);
    // + the course's other parents' collections, if those parents are in memory
}

private void removeFromCourses(Course course)
{
    _courses.Remove(course);
    // + the course's other parents' collections, if those parents are in memory
    course._context?.Remove(course);   // deletes the child
}
```

- **Creating a child** usually doesn't need `addTo`. The child's constructor assigns its parent, and the setter adds it to the parent's collection:
  ```csharp
  public Course AddCourse(string title)
  {
      // validate here
      return new Course(this, title);   // now in Courses
  }
  ```
  If the parent is tracked, `SaveChanges` finds the new child in its collection and inserts it.
- **Removing a child deletes it.** In a one-to-many aggregate the child can't exist without its parent, so `removeFrom` removes it from the collection and from its other parents' collections (when in memory), then marks it Deleted through its own context. A child never added to a context is just dropped. If other rows still reference the child and deletes are restrictive, `SaveChanges` refuses.
- **Moving a child** to another parent is a reference assignment: `course.Department = other`.

## Rules the analyzer enforces (DDD006)

Outside generated code:
- Calling `Add`, `Remove`, `Clear`, `UnionWith` or similar on a paired `[GenerateNavigation]` collection field is an error. Use the generated methods.
- Assigning a paired `[GenerateNavigation]` reference field outside a constructor is an error. Assign the property.
- Writing a generated foreign-key property or its field is an error everywhere, constructors included.

Unpaired navigations, such as `_coordinator` above or a self-reference chain like `PreviousYear`/`NextYear` with no inverse, aren't restricted.
