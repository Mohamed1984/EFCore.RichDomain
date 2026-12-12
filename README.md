# EFCore.RichDomain

**Write EF Core business logic with OOP patterns, as if every entity were in memory.**

EFCore.RichDomain is a C# source generator for rich domain models (DDD style) that makes that assumption hold. Navigate the object graph and keep the rules inside the entities: the generated code loads whatever isn't in memory when you reach it, keeps both ends of every relationship and its foreign key consistent immediately, and leaves persistence to `SaveChanges`. Relationships are private fields, with no public setters.

**Documentation:** [docs/](docs/README.md): design philosophy, overview, quick start, reference, best practices, limitations and internals.

For every `[GenerateNavigation]` field it generates:
- **the navigation property**, with a getter that lazy-loads synchronously once, and an async loader `Load{Name}Async()`;
- **a setter that keeps both ends in step**: the inverse collection or reference, and the foreign-key property;
- **foreign-key properties** (`DepartmentId`), written only by the navigation's setter;
- with `[GenerateAddRemove]`: `addTo{Name}` / `removeFrom{Name}` for one-to-many, `link{Name}` / `unlink{Name}Async` for many-to-many;
- **analyzers** that reject hand-written writes that would break that consistency (DDD006).

## Install

```xml
<PackageReference Include="EFCore.RichDomain" Version="1.0.16" PrivateAssets="all" />
<PackageReference Include="EFCore.RichDomain.Annotations" Version="1.0.4" />
```

The attributes are in the `EFCore.RichDomain.Annotations` namespace.

## Example

```csharp
using EFCore.RichDomain.Annotations;

[ModelEntity] public partial class Department
{
    [Key] public int Id { get; private set; }
    [GenerateNavigation, GenerateAddRemove, InverseProperty("Department")]
    internal HashSet<Course> _courses = new();

    public void AddCourse(Course c) => addToCourses(c);
}

[ModelEntity] public partial class Course
{
    public Course(Department d) { Department = d; }
    [Key] public int Id { get; private set; }
    [GenerateNavigation] internal Department _department = null!;
}
```

The generator adds to `Course`: `Department` (getter, setter that moves the course between the departments' sets), `LoadDepartmentAsync()`, and `public int DepartmentId { get; private set; }`. It adds to `Department`: `Courses` (read-only), `LoadCoursesAsync()`, `addToCourses`, `removeFromCourses`. Entities get a constructor that EF uses to inject the `DbContext`.

## The generator reads attributes only

The generator sees `[Key]` / `[PrimaryKey]`, `[ForeignKey]`, `[InverseProperty]`, `[Owned]` and its own attributes. **It never sees `OnModelCreating`.** Fluent configuration that changes keys or relationships (`HasKey`, `HasForeignKey`, `HasPrincipalKey`, `OwnsOne`) is invisible to it, and the generated code may not match.

Rules:
- Put `[ForeignKey]` and `[InverseProperty]` on the **field**; the generator copies them to the property, where EF reads them.
- Fields that generated code of the other entity updates (inverse collections and references) must be `internal` or wider.
- Collection fields are `HashSet<T>` or `List<T>`, initialized inline.
- **Keys:** `[PrimaryKey]` / `[Key]` on the type or a base; otherwise a property named `Id` or `{Type}Id`, as EF's convention finds it.
- A reference must target a key with a property. A shadow key gives **DDD007**.

## Primary keys only

`[GenerateNavigation]` relationships target the principal's **primary key**. A `[ForeignKey]` named `{navigation}{X}`, where `X` is a non-key property of the principal (`CurrencyCode` → `Currency.Code`), gives **DDD009**. Write alternate-key relationships by hand:

```csharp
public string CurrencyCode { get; private set; } = null!;
private Currency? _currency;                                        // no [GenerateNavigation]
public Currency Currency { get => _currency!; private set { CurrencyCode = value.Code; _currency = value; } }

// OnModelCreating
b.Entity<Price>().HasOne(p => p.Currency).WithMany(c => c.Prices)
    .HasForeignKey(p => p.CurrencyCode).HasPrincipalKey(c => c.Code);
```

A fluent-only `HasPrincipalKey` without `[ForeignKey]` can't be detected: don't combine it with `[GenerateNavigation]`.

## Owned types

Mark the type `[Owned]`; a `[GenerateNavigation]` reference to it gets no foreign key. A fluent-only `OwnsOne` isn't visible to the generator (DDD007). Owned collections (`OwnsMany`) aren't supported.

## Inheritance

TPH, TPT and TPC work for ordinary inherited navigations.

**Per-subclass inverse collections.** A reference on a base class can pair with a different collection per subclass:

```csharp
[ModelEntity] public abstract partial class Pet { [GenerateNavigation] internal Vet? _vet; }
[ModelEntity] public partial class Dog : Pet { }
[ModelEntity] public partial class Cat : Pet { }
[ModelEntity] public partial class Vet
{
    [GenerateNavigation, InverseProperty("Vet")] internal HashSet<Dog> _dogs = new();
    [GenerateNavigation, InverseProperty("Vet")] internal HashSet<Cat> _cats = new();
}
```

The property and `VetId` stay on `Pet`; its setter calls a generated hook, `OnVetChanged(old, value)`, which `Dog` and `Cat` override to update `_dogs` or `_cats`. Under **TPT**, EF reports `ForeignKeyPropertiesMappedToUnrelatedTables` (the column is in the base table, the relationships belong to the subclasses). It's a warning EF throws by default; ignore it:

```csharp
optionsBuilder.ConfigureWarnings(w => w.Ignore(RelationalEventId.ForeignKeyPropertiesMappedToUnrelatedTables));
```

The suppression applies to the whole context. Under TPT both subclasses share one database constraint, so they can't have different delete behaviors.

## One-to-one

Put `[ForeignKey]` on the **dependent's reference to its owner**. The owner gets no foreign key. On the owner's side, EF would make the owner the dependent. `[ForeignKey]` on neither side or both gives **DDD008**.

```csharp
[ModelEntity] public partial class Citizen
{
    [GenerateNavigation] internal Passport? _passport;
}
[ModelEntity] public partial class Passport
{
    public Passport(Citizen citizen) { Citizen = citizen; }
    [GenerateNavigation, ForeignKey("CitizenId"), DeleteOrphans] internal Citizen _citizen = null!;
}
```

- Both setters keep both ends in step: `new Passport(citizen)` sets `citizen.Passport`, and `citizen.Passport = p` sets `p.Citizen`.
- **The owner's setter loads the current dependent first**, synchronously, when it isn't loaded. The replaced dependent becomes an orphan for EF. There's no query after `LoadPassportAsync()` or an `Include`.
- **The generator deletes nothing.** What happens to a replaced dependent is EF's delete behavior:
  - With `[DeleteOrphans]` (it emits `[DeleteBehavior(DeleteBehavior.ClientCascade)]` on the property; EF's attribute isn't allowed on fields), EF deletes the orphan at `SaveChanges`. Also set the orphan timing in your context's constructors:
    ```csharp
    ChangeTracker.DeleteOrphansTiming = CascadeTiming.OnSaveChanges;   // Microsoft.EntityFrameworkCore.ChangeTracking
    ```
  - Without it, a required relationship under Restrict refuses the replacement ("association severed"): move or delete the old dependent first.

| Case | `[DeleteOrphans]` + OnSaveChanges | Restrict |
|---|---|---|
| replace a dependent | old one deleted at save | refused |
| replace, **then** move the old one to another owner | moved, kept | refused |
| move or delete the old one **first** | works | works |
| replace a dependent added but not saved | never inserted | refused |
| delete the owner, dependent loaded | dependent deleted | refused |
| delete the owner, dependent not loaded | database refuses | database refuses |
| swap two dependents in one save | refused | refused |

Costs and limits:
- Assigning to an owner whose dependent isn't loaded runs a **synchronous query**, once per owner in a loop. Use `Include` or `Load{Name}Async()` first. Don't assign while a query is still being enumerated (without MARS, SQL Server refuses a second reader).
- With ClientCascade, deleting the owner deletes its **loaded** dependent. An unloaded one is protected by the database constraint (NO ACTION).
- Until `SaveChanges`, a replaced dependent is still in memory (in other collections, state Unchanged).
- **Swaps** in one save are refused by EF (no cycle breaking, [dotnet/efcore#1699](https://github.com/dotnet/efcore/issues/1699)). Use two `SaveChanges` in one transaction: delete and recreate one dependent, or move it to a temporary owner first.
- Optional dependents (`Citizen? _citizen`) work too: the foreign key is nullable, and EF clears a replaced dependent's key instead of deleting it.

## Many-to-many with a payload join entity

`link{Name}` creates the join row with default payload values. Set the payload through the join entity's `DbSet`, or model the join entity explicitly when the payload matters at creation.

## Diagnostics

| Id | Severity | Meaning |
|---|---|---|
| DDD001 | Error | `[GenerateAddRemove]` on a field that isn't a collection |
| DDD002 | Error | a collection navigation field isn't initialized inline |
| DDD003 | Error | a navigation is written by more than one generated add/remove method |
| DDD004 | Warning | a reference has no determinable inverse although the target has collections of its type: add `[InverseProperty]` |
| DDD005 | Error | `[InverseProperty]` doesn't name a navigation that points back |
| DDD006 | Error | hand-written change to a paired navigation, a generated foreign key, or a call to a generated `On{Name}Changed` hook (analyzer) |
| DDD007 | Error | no foreign-key property can be generated (shadow principal key, name clash, column-count mismatch) |
| DDD008 | Error | a one-to-one relationship with `[ForeignKey]` on neither side or both |
| DDD009 | Error | a `[ForeignKey]` to an alternate key |
| DDD010 | Error | `[DeleteOrphans]` on a field that isn't a one-to-one dependent's reference |

## Tests

- `tests/EFCore.RichDomain.Tests`: runtime checks against EF Core on SQLite in memory (`dotnet run --project tests/EFCore.RichDomain.Tests`; the exit code is the number of failures).
- `tests/EFCore.RichDomain.DiagnosticTests`: one build per expected diagnostic (`bash tests/EFCore.RichDomain.DiagnosticTests/check-diagnostics.sh`).

## Building and releasing

- CI (`.github/workflows/ci.yml`) builds the solution and runs both test suites on every push and pull request.
- Releases (`.github/workflows/release.yml`): set `PackageVersion` in the project files, then push a tag `v<generator version>` (for example `v1.0.16`). The workflow checks that the tag matches, runs the tests, and pushes both packages to nuget.org (a package whose version is already there is skipped). It publishes with [nuget.org trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing): no API key is stored; a trusted-publishing policy on nuget.org (owner `Mohamed1984`, repository `EFCore.RichDomain`, workflow `release.yml`, no environment) lets the workflow exchange GitHub's OIDC token for a one-hour key.

## License

MIT. See [LICENSE](LICENSE).
