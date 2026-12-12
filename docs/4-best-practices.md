# 4. Best practices

The generator is built around one idea: **write business logic with OOP patterns, as if every entity were in memory** (see [Design philosophy](1-overview.md#design-philosophy-write-the-model-as-if-every-entity-were-in-memory)). This page turns that idea into concrete structure.

## Think in objects, not queries

When you write a business rule, ask *"which objects does this rule involve, and how do I reach them?"*, not *"which rows do I need to query?"* Then write it as a method on the entity that owns the rule, reaching related objects through their navigations:

| Instead of | Write |
|---|---|
| `db.Lines.Where(l => l.OrderId == id).Sum(l => l.Total)` in a service | `(await order.LoadLinesAsync()).Sum(l => l.Total)` in `Order` |
| `line.OrderId = other.Id` | `line.MoveTo(other)`, which assigns `Order` |
| `if (course.Kind == Kind.Credit) ... else ...` | a virtual method overridden in `CreditCourse` and `LevelCourse` |
| `db.Remove(line)` from a service | `order.RemoveLine(line)`, which validates, then calls `removeFromLines` |

The only sign of the database in business code is `await` on `Load{Name}Async()`. Queries, `Include` and transactions belong to the code that starts an operation, not to the rules.

## Put the business logic in the model

Entities own their rules. A service or controller loads an aggregate, calls **one** business method, and saves:

```csharp
// application layer: no rules here
public async Task AddPrerequisiteAsync(int courseId, int prerequisiteId, User user)
{
    var course = await db.Courses.FindAsync(courseId) ?? throw new NotFoundException();
    var prerequisite = await db.Courses.FindAsync(prerequisiteId) ?? throw new NotFoundException();
    await course.AddPrerequisiteAsync(prerequisite, user);
    await db.SaveChangesAsync();
}
```

```csharp
// the model: all the rules
public partial class Course
{
    [GenerateNavigation, GenerateAddRemove]
    private HashSet<Course> _prerequisites = new();

    [GenerateNavigation, InverseProperty(nameof(Prerequisites))]
    private HashSet<Course> _dependents = new();

    public async Task AddPrerequisiteAsync(Course prerequisite, User user)
    {
        var curriculum = await LoadCurriculumAsync();
        if (!await curriculum.CanEditAsync(user))
            throw new ValidationException("Only the curriculum's author can change prerequisites.");

        if ((await LoadPrerequisitesAsync()).Contains(prerequisite))
            return;
        if (await prerequisite.DependsOnAsync(this))
            throw new ValidationException($"{prerequisite} already requires {this}: that would be a cycle.");

        linkPrerequisites(prerequisite);
    }

    private async Task<bool> DependsOnAsync(Course other)
    {
        var seen = new HashSet<Course>();
        var queue = new Queue<Course>([this]);
        while (queue.TryDequeue(out var course))
        {
            if (course == other) return true;
            if (!seen.Add(course)) continue;
            foreach (var p in await course.LoadPrerequisitesAsync())
                queue.Enqueue(p);
        }
        return false;
    }
}
```

Why this works with the generator:
- The entity can load what it needs (`LoadCurriculumAsync`, `LoadPrerequisitesAsync`) without a `DbContext` parameter.
- The relationship can only change through `linkPrerequisites`, which is private, so the rule can't be bypassed. DDD006 rejects `_prerequisites.Add(...)`.
- Authorization rules that belong to the domain ("only the author may edit") live next to the data they protect. The acting user is a parameter.

## Structure the model

**One project for the model.** Put the entities, with both packages, in one project. The generated code uses `Microsoft.EntityFrameworkCore`, so that project references EF Core. The `DbContext` may live there or in a project that references it.

**Organize by aggregate.** Keep each aggregate's root and children together, for example in a folder per aggregate. Within an aggregate:
- **the root** has public business methods, and `[GenerateAddRemove]` on the collections of children it owns;
- **children** have `internal` constructors that take their parent, called only from the root;
- **references to other aggregates** are plain `[GenerateNavigation]` references. Their inverse collections (if any) have no `[GenerateAddRemove]`: the other aggregate doesn't own them.

```
Model/
  Ordering/      Order.cs (root), OrderLine.cs
  Catalog/       Product.cs (root), Category.cs
  Customers/     Customer.cs (root), Address.cs ([Owned])
  ShopContext.cs
```

## Design each entity

```csharp
[ModelEntity]
public partial class Order
{
    public Order(Customer customer) => Customer = customer;      // invariants in the constructor

    [Key] public int Id { get; private set; }
    public OrderStatus Status { get; private set; }               // changed by methods only
    public DateTime? SubmittedAt { get; private set; }

    [GenerateNavigation] private Customer _customer = null!;      // private: only Order reassigns it

    [GenerateNavigation, GenerateAddRemove, InverseProperty("Order")]
    internal HashSet<OrderLine> _lines = new();                    // internal: OrderLine's setter updates it

    public OrderLine AddLine(Product product, int quantity) { ... }
    public void RemoveLine(OrderLine line) { EnsureOpen(); removeFromLines(line); }

    public async Task SubmitAsync()
    {
        EnsureOpen();
        if ((await LoadLinesAsync()).Count == 0)
            throw new ValidationException("An empty order can't be submitted.");
        Status = OrderStatus.Submitted;
        SubmittedAt = DateTime.UtcNow;
    }

    private void EnsureOpen()
    {
        if (Status != OrderStatus.Open) throw new ValidationException("The order is closed.");
    }
}
```

Guidelines:
- **Scalars have private setters** when a rule governs them; change them through methods ("tell, don't ask": `order.SubmitAsync()`, not `order.Status = Submitted` in a service).
- **Choose each reference field's accessibility deliberately.** It becomes the setter's: `private` when only the entity itself may reassign it, `internal` when other entities of the model do.
- **Inverse collections that another entity's generated code updates must be `internal`.**
- **Constructors take the required references** and assign the properties, never the fields, so the inverses are updated. You don't need a parameterless constructor for EF: it uses the generated `protected Order(DbContext)`.
- **Initialize non-nullable properties inline** (`= ""`, `= null!`) to avoid CS8618 from the generated constructor.
- **Wrap generated methods** (`addTo`, `removeFrom`, `link`, `unlink`) in public methods that validate first. Don't make them public by forwarding without checks.

## Load asynchronously

In business code, use `Load{Name}Async()` rather than the navigation getters:

```csharp
var lines = await LoadLinesAsync();     // yes
var lines = Lines;                      // a synchronous query on first read: avoid in business code
```

The getters load synchronously, which blocks a thread on I/O. They exist because EF needs a navigation property, and for code that can't be async: `ToString()`, `CompareTo()`, constructors, and data binding. After a load, `Include` or assignment, the getter returns the in-memory value without a query.

- Make business methods that load `async` and return `Task`, even when they return nothing.
- Call `Load{Name}Async()` freely: it loads once per entity, then returns the in-memory value.
- In a loop over many entities, load the data up front with `Include` instead of one query per entity (N+1):
  ```csharp
  var orders = await db.Orders.Include(o => o.Lines).Where(...).ToListAsync();
  foreach (var order in orders) await order.SubmitAsync();   // LoadLinesAsync: no query
  ```
- Use the filter parameter to load part of a large collection:
  ```csharp
  var recent = await LoadOrdersAsync(q => q.Where(o => o.SubmittedAt > since));
  ```
- Don't change navigations while a query on the same context is still being enumerated. Materialize it first (`ToListAsync`). A setter that needs to load (one-to-one owners) would open a second reader.

## Use OOP, not type switches

- **Polymorphism over conditionals.** When behavior differs by kind, use subclasses with `virtual` or `abstract` methods instead of `if (x is CreditCourse)`. The generator supports hierarchies, including per-subclass inverse collections (see [Inheritance](3-reference/inheritance.md)).
  ```csharp
  public abstract partial class StudyProgram
  {
      public abstract Task<decimal> CalculateFeeAsync(Student student);
  }
  public partial class CreditProgram : StudyProgram
  {
      public override async Task<decimal> CalculateFeeAsync(Student student)
          => (await student.LoadRegisteredHoursAsync()) * HourFee;
  }
  ```
- **Value objects** as `[Owned]` types: immutable, replaced as a whole.
- **Encapsulation is enforced, not just recommended.** The analyzer turns direct writes to paired fields and foreign keys into compile errors. Don't suppress DDD006: fix the code.

## Deleting

- **Children of an aggregate:** `removeFrom{Name}` on the root deletes them.
- **Make deletes restrictive by default.** EF's default for required relationships is cascade, which can silently delete more than intended. A convention can make every relationship Restrict, so deletes fail loudly unless handled. An attribute or explicit fluent setting, such as `[DeleteOrphans]`, still wins:
  ```csharp
  sealed class RestrictDeletesConvention : IModelFinalizingConvention
  {
      public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
      {
          foreach (var fk in modelBuilder.Metadata.GetEntityTypes().SelectMany(t => t.GetDeclaredForeignKeys()).ToList())
              if (!fk.IsOwnership)
                  fk.Builder.OnDelete(DeleteBehavior.Restrict);
      }
  }

  // in the DbContext
  protected override void ConfigureConventions(ModelConfigurationBuilder builder)
      => builder.Conventions.Add(_ => new RestrictDeletesConvention());
  ```
- **One-to-one replacements:** `[DeleteOrphans]` with `DeleteOrphansTiming = OnSaveChanges` (see [One-to-one](3-reference/one-to-one.md)).

## One business operation, one SaveChanges

Generated code changes memory only. Call `SaveChanges` once per business operation, so the operation's changes are saved atomically. Use an explicit transaction only for operations EF can't do in one save, such as swapping one-to-one dependents.

## Test the model without a database

An entity created in code has no `_context`, so its navigations never query: getters and loaders return what's in memory. Because generated code keeps both ends consistent, you can build an aggregate in a unit test and exercise its rules directly:

```csharp
[Fact]
public async Task Submitting_an_empty_order_fails()
{
    var order = new Order(new Customer("Ann"));
    await Assert.ThrowsAsync<ValidationException>(() => order.SubmitAsync());
}

[Fact]
public void Moving_a_post_updates_both_blogs()
{
    var a = new Blog("A"); var b = new Blog("B");
    var post = a.Publish("Hello");
    post.MoveTo(b);
    Assert.Empty(a.Posts);
    Assert.Single(b.Posts);
}
```

Test persistence behavior, such as delete rules and orphan handling, against a real provider (SQLite in memory is a good start).
