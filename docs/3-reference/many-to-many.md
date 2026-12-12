# Many-to-many

Collections on both sides, paired with `[InverseProperty]` or by convention. EF Core maps them as skip navigations with an implicit join table.

```csharp
[ModelEntity] public partial class Post
{
    [Key] public int Id { get; private set; }

    [GenerateNavigation, GenerateAddRemove, InverseProperty("Posts")]
    internal HashSet<Tag> _tags = new();

    public bool AddTag(Tag tag) => linkTags(tag);
    public Task<bool> RemoveTagAsync(Tag tag) => unlinkTagsAsync(tag);
}

[ModelEntity] public partial class Tag
{
    [Key] public int Id { get; private set; }

    [GenerateNavigation] internal HashSet<Post> _posts = new();
}
```

Both sides get a read-only collection and an async loader, as described in [Annotations](annotations.md#generatenavigation). The side with `[GenerateAddRemove]` also gets link and unlink methods. Put it on the side whose aggregate owns the association, here `Post`.

## Link and unlink

```csharp
/// Links the pair in memory; SaveChanges inserts the join row.
private protected bool linkTags(Tag tag)
{
    if (!_tags.Add(tag)) return false;
    tag._posts.Add(this);
    return true;
}

/// Unlinks the pair in memory; SaveChanges deletes the join row.
private protected async Task<bool> unlinkTagsAsync(Tag tag)
{
    // load just this pair when it may be in the database but isn't in memory
    if (!_isTagsLoaded && !_tags.Contains(tag) && _context is { } ctx && tag._context is not null)
        await ctx.Entry(this).Collection(e => e.Tags).Query().Where(x => x == tag).LoadAsync();
    if (!_tags.Remove(tag)) return false;
    tag._posts.Remove(this);
    return true;
}
```

**`link`**
- Changes memory only, on both sides. `SaveChanges` inserts the join row.
- Returns `false` if the pair is already linked **in memory**.
- If the pair is linked in the database but not loaded, `link` returns `true` and `SaveChanges` fails on the join table's primary key. When that's possible, load first:
  ```csharp
  public async Task AddTagAsync(Tag tag)
  {
      if ((await LoadTagsAsync()).Contains(tag)) return;
      linkTags(tag);
  }
  ```

**`unlinkAsync`**
- Changes memory only, on both sides. `SaveChanges` deletes the join row.
- If the pair might be in the database but isn't in memory, it first loads just that pair, with one filtered query, and EF's fix-up adds it to both collections. It skips the query when memory already settles the question: the collection is loaded, the pair is already in memory, or either entity was never saved.
- Returns `false` if the pair isn't linked.

Neither method deletes the entities themselves.

## Self-referencing many-to-many

Name the inverse explicitly, since both collections have the same element type:

```csharp
[ModelEntity] public partial class Course
{
    [GenerateNavigation, GenerateAddRemove]
    internal HashSet<Course> _prerequisites = new();

    [GenerateNavigation, InverseProperty(nameof(Prerequisites))]
    internal HashSet<Course> _dependents = new();

    public bool Require(Course course) => linkPrerequisites(course);
}
```

`Prerequisites` is a generated property. `nameof` works because the generator and the compiler see the same compilation.

## Join entities with a payload

`link` creates the implicit join row with default values for any extra columns. If the join row carries data, such as an enrollment's grade, model the join entity explicitly as two many-to-one relationships:

```csharp
[ModelEntity, PrimaryKey(nameof(StudentId), nameof(CourseId))]
public partial class Enrollment
{
    public Enrollment(Student student, Course course) { Student = student; Course = course; }

    [GenerateNavigation] internal Student _student = null!;
    [GenerateNavigation] internal Course _course = null!;
    public int Grade { get; set; }
}
```

The two references identify the enrollment, so they get `init` accessors (see [identifying references](many-to-one.md#identifying-references)). `new Enrollment(student, course)` adds it to both `Student.Enrollments` and `Course.Enrollments`. With `[GenerateAddRemove]` on `Student._enrollments`, `removeFromEnrollments(e)` removes it from both and deletes it.

## Per-subclass inverse collections

A many-to-many collection with `[GenerateAddRemove]` on a base class can pair with a different collection in each subclass, such as `Teacher.CreditCourses` for `CreditCourse` and `Teacher.LevelCourses` for `LevelCourse`. Then `link` and `unlink` are declared `abstract` in an abstract base (`virtual` otherwise), and each subclass overrides them to update its own typed collection. See [Inheritance](inheritance.md).

## Analyzer rules (DDD006)

Calling `Add`, `Remove`, `Clear` and similar on either side's field is an error outside generated code. Use `link`/`unlink`. If neither side has `[GenerateAddRemove]`, the diagnostic tells you to add it.
