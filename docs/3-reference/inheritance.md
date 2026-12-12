# Inheritance: TPH, TPT, TPC

EF Core maps an inheritance hierarchy in one of three ways, plus a fourth arrangement that's common in domain models:

| Strategy | Tables | EF configuration |
|---|---|---|
| **TPH**, table per hierarchy (EF's default) | one table for the hierarchy, with a discriminator column | none |
| **TPT**, table per type | a table for the base's columns, plus one per subclass for its own columns, joined by key | `UseTptMappingStrategy()` |
| **TPC**, table per concrete type | one table per concrete class, each with every column; no base table | `UseTpcMappingStrategy()` |
| **Unmapped base** | the base isn't an EF entity; each subclass is a separate root entity with its own table | map only the subclasses |

The generator doesn't need to know the strategy: the generated code is the same for all four. Choose the strategy in `OnModelCreating` as usual. That's allowed, because it doesn't change keys or relationships.

## Entities in a hierarchy

Put `[ModelEntity]` on the base and on each subclass, and make all of them `partial`:

```csharp
[ModelEntity] public abstract partial class Pet
{
    protected Pet(Person owner) { Owner = owner; }
    [Key] public int Id { get; private set; }
    [GenerateNavigation] internal Person _owner = null!;
}

[ModelEntity] public partial class Dog : Pet
{
    public Dog(Person owner) : base(owner) { }
}
```

- The base gets the `DbContext` constructor and `_context`. Each subclass gets `protected Dog(DbContext context) : base(context)`.
- Navigations declared on the base are inherited, together with their foreign-key properties and loaders.
- A subclass may declare its own navigations. If a subclass's reference uses a foreign-key column the base already generates, the base's field becomes `private protected` so the subclass's setter can write it.
- For an unmapped base, give each subclass its own table, for example with `[Table("Dogs")]`, and map only the subclasses.

## Ordinary inherited navigations

A base reference paired with one collection works under every strategy:

```csharp
[ModelEntity] public partial class Person
{
    [GenerateNavigation, InverseProperty("Owner")] internal HashSet<Pet> _pets = new();
}
```

`dog.Owner = ann` moves the dog between people's `Pets`, exactly as described in [Many-to-one](many-to-one.md).

## Per-subclass inverse collections

Sometimes the inverse is typed per subclass: a `Vet` keeps `Dogs` and `Cats`, not `Pets`, and the base reference `Pet.Vet` pairs with a different collection in each subclass.

```csharp
[ModelEntity] public abstract partial class Pet
{
    [GenerateNavigation] internal Vet? _vet;
    public void AssignVet(Vet? vet) => Vet = vet;
}
[ModelEntity] public partial class Dog : Pet { ... }
[ModelEntity] public partial class Cat : Pet { ... }

[ModelEntity] public partial class Vet
{
    [GenerateNavigation, InverseProperty("Vet")] internal HashSet<Dog> _dogs = new();
    [GenerateNavigation, InverseProperty("Vet")] internal HashSet<Cat> _cats = new();
}
```

EF Core builds one relationship per subclass: `Dog.Vet ↔ Vet.Dogs` and `Cat.Vet ↔ Vet.Cats`. The generator keeps the property, the loader and `VetId` on `Pet`, and delegates the collection update to a hook that each subclass overrides. This is the template-method pattern:

```csharp
// Pet.g.cs
public Vet? Vet
{
    get { ... }
    internal set
    {
        _vetId = value?.Id;
        if (ReferenceEquals(_vet, value)) { _isVetLoaded = true; return; }
        OnVetChanged(_vet, value);
        _vet = value;
        _isVetLoaded = true;
    }
}
private protected abstract void OnVetChanged(Vet? old, Vet? value);   // virtual and empty in a non-abstract base

// Dog.g.cs
private protected override void OnVetChanged(Vet? old, Vet? value)
{
    old?._dogs.Remove(this);
    value?._dogs.Add(this);
}
```

A subclass with no inverse collection gets an empty override. Only the base's setter may call the hook: DDD006 reports hand-written calls.

**Many-to-many per subclass.** A `[GenerateAddRemove]` many-to-many collection on the base whose inverse is typed per subclass works the same way: `link{Name}` and `unlink{Name}Async` are abstract in the base (virtual in a non-abstract base) and overridden in each subclass.

### Per-subclass relationships under TPT

Under TPT, the `VetId` column lives in the base table, while the relationships belong to the subclasses. EF reports `ForeignKeyPropertiesMappedToUnrelatedTables`, a warning it throws as an exception by default. Ignore it:

```csharp
using Microsoft.EntityFrameworkCore.Diagnostics;

protected override void OnConfiguring(DbContextOptionsBuilder options) =>
    options.ConfigureWarnings(w => w.Ignore(RelationalEventId.ForeignKeyPropertiesMappedToUnrelatedTables));
```

Costs:
- The suppression applies to the whole context.
- Both subclasses share one database constraint on the base table, so they can't have different delete behaviors.
- The test suite verifies TPT with SQLite's `EnsureCreated`. Check the migration your provider produces.

TPH, TPC and unmapped bases need no suppression.

| Strategy | Per-subclass references |
|---|---|
| TPH | work |
| TPT | work with the warning suppressed; one shared constraint on the base table |
| TPC | work |
| Unmapped base | work |
